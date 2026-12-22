// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Ownership.Tests;

public sealed class ConsulLeaseServiceTests : IDisposable
{
    private const string SessionText = "0ddbea7d-4e4a-8513-5874-b4f82890d678";

    private const string OtherSessionText = "1a5b9365-3088-a869-c00d-e43ed5a0143e";

    private const string LeasePath = "ncode-coordination/prod/ttcell/_l/tres/";

    private const string ReadRoute = "/v1/kv/ncode-coordination/prod/ttcell/_l/tres/?consistent";

    private const string BlockingRoute =
        "/v1/kv/ncode-coordination/prod/ttcell/_l/tres/?index=1&wait=50000ms";

    private const string BoundRenewalMessage =
        "A grant bound to a session lives as its session does, so it is never renewed.";

    private const ulong StoredIndex = 7;

    private const ulong CreatedIndex = 9;

    private const ulong NoDeadline = 0;

    private const ulong PastDeadline = 1_767_225_599_000;

    private const ulong LiveDeadline = 1_767_229_200_000;

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static Keyspace OtherKeyspace { get; } = new("prod", "other");

    private static CoordinationKey Resource { get; } = Keyspace.CreateKey("res");

    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static TimeSpan Minute { get; } = TimeSpan.FromMinutes(1);

    private static TimeToLive TimeToLive { get; } = new(Minute);

    private static SessionId Session { get; } = new(Keyspace, SessionText);

    private static SessionId OtherKeyspaceSession { get; } = new(OtherKeyspace, SessionText);

    private static LeaseTerms Expiring { get; } = LeaseTerms.ForTimeToLive(TimeToLive);

    private static LeaseTerms Bound { get; } = LeaseTerms.ForSession(Session);

    private static OwnerToken Owner { get; } = new("own1");

    private static OwnerToken StoredOwner { get; } = new("own0");

    private static FencingToken StoredToken { get; } = new((long)StoredIndex);

    private static FencingToken CreatedToken { get; } = new((long)CreatedIndex);

    private static LeaseGrant Grant { get; } = new(Resource, StoredToken, Owner, Expiring);

    private static LeaseGrant BoundGrant { get; } = new(Resource, StoredToken, Owner, Bound);

    private static OperationOptions WithExtension { get; } =
        new()
        {
            Extensions = ImmutableDictionary<string, string>.Empty.Add("consul.unknown", "on"),
        };

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private static ConsulScriptedAnswer Stored(ulong deadline, string? session, OwnerToken owner)
    {
        var value = ConsulStates.WriteGrant(Resource, owner);
        var entry = new ConsulKvEntry
        {
            Key = LeasePath,
            Value = value,
            Flags = deadline,
            Session = session,
            CreateIndex = StoredIndex,
            ModifyIndex = StoredIndex,
        };

        return ConsulScriptedAnswer.Stored(entry);
    }

    private static ConsulScriptedAnswer Created()
    {
        var entry = new ConsulKvEntry { Key = LeasePath, CreateIndex = CreatedIndex };

        return ConsulScriptedAnswer.AppliedWith(entry);
    }

    private ConsulLeaseService CreateService(ConsulScriptedHandler handler)
    {
        var time = new FakeTimeProvider(Start);
        var store = ConsulScriptedServers.CreateStore(Scope, handler, time);
        var tokens = new ConsulFixedTokens(Owner);

        return new ConsulLeaseService(store, tokens);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullStore_Throws()
    {
        var tokens = new ConsulFixedTokens(Owner);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulLeaseService(null!, tokens)
        );

        Assert.Equal("store", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullTokens_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var time = new FakeTimeProvider(Start);
        var store = ConsulScriptedServers.CreateStore(Scope, handler, time);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulLeaseService(store, null!)
        );

        Assert.Equal("tokens", exception.ParamName);
    }

    #endregion

    #region TryAcquireAsync Tests

    [Fact]
    public async Task TryAcquireAsync_NullResource_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .TryAcquireAsync(null!, Expiring, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("resource", exception.ParamName);
    }

    [Fact]
    public async Task TryAcquireAsync_NullTerms_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .TryAcquireAsync(Resource, null!, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("terms", exception.ParamName);
    }

    [Fact]
    public async Task TryAcquireAsync_OptionsWithAnExtension_ThrowsUnsupportedWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .TryAcquireAsync(
                    Resource,
                    Expiring,
                    WithExtension,
                    TestContext.Current.CancellationToken
                )
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task TryAcquireAsync_SessionTheProviderNeverIssued_ReturnsSessionEndedWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);
        var terms = LeaseTerms.ForSession(OtherKeyspaceSession);

        var result = await service.TryAcquireAsync(
            Resource,
            terms,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(LeaseAcquireResult.SessionEnded, result);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task TryAcquireAsync_FreeResource_ReadsItsKeyConsistentlyFirst()
    {
        var created = Created();
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, created);
        var service = CreateService(handler);

        await service.TryAcquireAsync(
            Resource,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        var requests = handler.Requests;
        Assert.Equal(2, requests.Count);
        Assert.Equal(ReadRoute, requests[0].Target);
    }

    [Fact]
    public async Task TryAcquireAsync_FreeResource_ReturnsTheCreateIndexAsTheFencingToken()
    {
        var created = Created();
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, created);
        var service = CreateService(handler);

        var result = await service.TryAcquireAsync(
            Resource,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(CreatedToken, result.Grant?.FencingToken);
    }

    [Fact]
    public async Task TryAcquireAsync_FreeResource_ReturnsTheDrawnOwnerToken()
    {
        var created = Created();
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, created);
        var service = CreateService(handler);

        var result = await service.TryAcquireAsync(
            Resource,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(Owner, result.Grant?.Owner);
    }

    [Fact]
    public async Task TryAcquireAsync_FreeResource_ReturnsTheTerms()
    {
        var created = Created();
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, created);
        var service = CreateService(handler);

        var result = await service.TryAcquireAsync(
            Resource,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(Expiring, result.Grant?.Terms);
    }

    [Fact]
    public async Task TryAcquireAsync_KeyPastItsDeadline_ReplacesItWithADeleteCasOfItsIndex()
    {
        var past = Stored(PastDeadline, null, StoredOwner);
        var created = Created();
        var handler = new ConsulScriptedHandler(past, created);
        var service = CreateService(handler);

        await service.TryAcquireAsync(
            Resource,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.DeleteCas, operations[0].Verb);
    }

    [Fact]
    public async Task TryAcquireAsync_LiveGrant_ReturnsHeldWithoutATransaction()
    {
        var live = Stored(LiveDeadline, null, StoredOwner);
        var handler = new ConsulScriptedHandler(live);
        var service = CreateService(handler);

        var result = await service.TryAcquireAsync(
            Resource,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(LeaseAcquireResult.Held, result);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task TryAcquireAsync_KeyThatAnotherSessionHolds_ReturnsHeld()
    {
        var held = Stored(NoDeadline, OtherSessionText, StoredOwner);
        var handler = new ConsulScriptedHandler(held);
        var service = CreateService(handler);

        var result = await service.TryAcquireAsync(
            Resource,
            Bound,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(LeaseAcquireResult.Held, result);
    }

    [Fact]
    public async Task TryAcquireAsync_KeyThatTheSameSessionHolds_ReturnsItsGrantWithoutATransaction()
    {
        var held = Stored(NoDeadline, SessionText, StoredOwner);
        var handler = new ConsulScriptedHandler(held);
        var service = CreateService(handler);

        var result = await service.TryAcquireAsync(
            Resource,
            Bound,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.True(result.IsAcquired);
        Assert.Equal(StoredToken, result.Grant.FencingToken);
        Assert.Equal(StoredOwner, result.Grant.Owner);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task TryAcquireAsync_SessionEnded_ReturnsSessionEnded()
    {
        var ended = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, ended);
        var service = CreateService(handler);

        var result = await service.TryAcquireAsync(
            Resource,
            Bound,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(LeaseAcquireResult.SessionEnded, result);
    }

    [Fact]
    public async Task TryAcquireAsync_LockRefused_ReturnsHeld()
    {
        var refused = ConsulScriptedAnswer.RolledBack(2);
        var handler = new ConsulScriptedHandler(
            ConsulScriptedAnswer.NotFound,
            refused,
            ConsulScriptedAnswer.NotFound
        );
        var service = CreateService(handler);

        var result = await service.TryAcquireAsync(
            Resource,
            Bound,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(LeaseAcquireResult.Held, result);
    }

    [Fact]
    public async Task TryAcquireAsync_KeyCreatedBeforeTheTransaction_ReadsItAgainAndReturnsHeld()
    {
        var changed = ConsulScriptedAnswer.RolledBack(0);
        var live = Stored(LiveDeadline, null, StoredOwner);
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, changed, live);
        var service = CreateService(handler);

        var result = await service.TryAcquireAsync(
            Resource,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(LeaseAcquireResult.Held, result);
        Assert.Equal(3, handler.Requests.Count);
    }

    #endregion

    #region RenewAsync Tests

    [Fact]
    public async Task RenewAsync_NullGrant_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .RenewAsync(null!, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("grant", exception.ParamName);
    }

    [Fact]
    public async Task RenewAsync_NullTimeToLive_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.RenewAsync(Grant, null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    [Fact]
    public async Task RenewAsync_GrantBoundToASession_ThrowsForTheGrant()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service
                .RenewAsync(BoundGrant, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("grant", exception.ParamName);
    }

    [Fact]
    public async Task RenewAsync_GrantBoundToASession_ThrowsTheBoundRenewalMessage()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service
                .RenewAsync(BoundGrant, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.StartsWith(BoundRenewalMessage, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenewAsync_OptionsWithAnExtension_ThrowsUnsupported()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .RenewAsync(Grant, TimeToLive, WithExtension, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
    }

    [Fact]
    public async Task RenewAsync_KeyThatHoldsTheGrant_ReturnsTrue()
    {
        var live = Stored(LiveDeadline, null, Owner);
        var handler = new ConsulScriptedHandler(live, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        var renewed = await service.RenewAsync(
            Grant,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.True(renewed);
    }

    [Fact]
    public async Task RenewAsync_GrantThatEnded_ReturnsFalse()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        var renewed = await service.RenewAsync(
            Grant,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.False(renewed);
    }

    [Fact]
    public async Task RenewAsync_Grant_ReadsTheResourcesKey()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        await service.RenewAsync(Grant, TimeToLive, null, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(ReadRoute, request.Target);
    }

    #endregion

    #region ReleaseAsync Tests

    [Fact]
    public async Task ReleaseAsync_NullGrant_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.ReleaseAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("grant", exception.ParamName);
    }

    [Fact]
    public async Task ReleaseAsync_OptionsWithAnExtension_ThrowsUnsupported()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .ReleaseAsync(Grant, WithExtension, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
    }

    [Fact]
    public async Task ReleaseAsync_KeyThatHoldsTheGrant_ReturnsTrue()
    {
        var live = Stored(NoDeadline, SessionText, Owner);
        var handler = new ConsulScriptedHandler(live, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        var released = await service.ReleaseAsync(
            BoundGrant,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.True(released);
    }

    [Fact]
    public async Task ReleaseAsync_GrantThatEnded_ReturnsFalse()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        var released = await service.ReleaseAsync(
            Grant,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.False(released);
    }

    #endregion

    #region WaitForReleaseAsync Tests

    [Fact]
    public async Task WaitForReleaseAsync_NullResource_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.WaitForReleaseAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("resource", exception.ParamName);
    }

    [Fact]
    public async Task WaitForReleaseAsync_OptionsWithAnExtension_ThrowsUnsupported()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .WaitForReleaseAsync(Resource, WithExtension, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
    }

    [Fact]
    public async Task WaitForReleaseAsync_FreeResource_CompletesAfterOneConsistentRead()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        await service.WaitForReleaseAsync(Resource, null, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(ReadRoute, request.Target);
    }

    [Fact]
    public async Task WaitForReleaseAsync_KeyPastItsDeadline_CompletesAfterOneRead()
    {
        var past = Stored(PastDeadline, null, StoredOwner);
        var handler = new ConsulScriptedHandler(past);
        var service = CreateService(handler);

        await service.WaitForReleaseAsync(Resource, null, TestContext.Current.CancellationToken);

        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task WaitForReleaseAsync_KeyThatASessionHolds_WaitsInABlockingReadUntilItIsGone()
    {
        var held = Stored(NoDeadline, SessionText, StoredOwner);
        var handler = new ConsulScriptedHandler(held, ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        await service.WaitForReleaseAsync(Resource, null, TestContext.Current.CancellationToken);

        var requests = handler.Requests;
        Assert.Equal(2, requests.Count);
        Assert.Equal(BlockingRoute, requests[1].Target);
    }

    #endregion
}
