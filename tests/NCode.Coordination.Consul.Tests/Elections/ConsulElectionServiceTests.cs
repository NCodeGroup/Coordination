// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Ownership;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tests;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Elections.Tests;

public sealed class ConsulElectionServiceTests : IDisposable
{
    private const string SessionText = "0ddbea7d-4e4a-8513-5874-b4f82890d678";

    private const string OtherSessionText = "1a5b9365-3088-a869-c00d-e43ed5a0143e";

    private const string RolePath = "ncode-coordination/prod/ttcell/_e/trole/";

    private const string ReadRoute = "/v1/kv/ncode-coordination/prod/ttcell/_e/trole/?consistent";

    private const ulong StoredIndex = 7;

    private const ulong CreatedIndex = 9;

    private const ulong LaterIndex = 11;

    private const ulong NoDeadline = 0;

    private const ulong PastDeadline = 1_767_225_599_000;

    private const ulong Deadline = 1_767_225_602_000;

    private const ulong LiveDeadline = 1_767_229_200_000;

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static Keyspace OtherKeyspace { get; } = new("prod", "other");

    private static CoordinationKey Role { get; } = Keyspace.CreateKey("role");

    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static TimeSpan Minute { get; } = TimeSpan.FromMinutes(1);

    private static TimeSpan PastTheDeadline { get; } = TimeSpan.FromSeconds(2);

    private static TimeToLive TimeToLive { get; } = new(Minute);

    private static SessionId Session { get; } = new(Keyspace, SessionText);

    private static LeaseTerms Expiring { get; } = LeaseTerms.ForTimeToLive(TimeToLive);

    private static LeaseTerms Bound { get; } = LeaseTerms.ForSession(Session);

    private static OwnerToken Owner { get; } = new("own1");

    private static OwnerToken StoredOwner { get; } = new("own0");

    private static FencingToken StoredTerm { get; } = new((long)StoredIndex);

    private static FencingToken CreatedTerm { get; } = new((long)CreatedIndex);

    private static FencingToken LaterTerm { get; } = new((long)LaterIndex);

    private static byte[] Data { get; } = "node-a"u8.ToArray();

    private static byte[] StoredData { get; } = "node-b"u8.ToArray();

    private static byte[] Foreign { get; } = "{}"u8.ToArray();

    private static Leader StoredLeader { get; } = new(Role, StoredTerm, StoredData);

    private static Leadership Leadership { get; } = new(StoredLeader, StoredOwner, Expiring);

    private static Leadership BoundLeadership { get; } = new(StoredLeader, StoredOwner, Bound);

    private static OperationOptions WithExtension { get; } =
        new()
        {
            Extensions = ImmutableDictionary<string, string>.Empty.Add("consul.unknown", "on"),
        };

    private ConsulTestScope Scope { get; } = new();

    private FakeTimeProvider Time { get; } = new(Start);

    public void Dispose() => Scope.Dispose();

    private static ConsulKvEntry EntryOf(ulong index, ulong deadline, string? session)
    {
        var value = ConsulStates.WriteGrant(Role, StoredOwner, StoredData);

        return new ConsulKvEntry
        {
            Key = RolePath,
            Value = value,
            Flags = deadline,
            Session = session,
            CreateIndex = index,
            ModifyIndex = index,
        };
    }

    private static ConsulScriptedAnswer LeaderAt(ulong index, ulong deadline)
    {
        var entry = EntryOf(index, deadline, null);

        return ConsulScriptedAnswer.Stored(entry) with
        {
            Index = index,
        };
    }

    private static ConsulScriptedAnswer HeldBy(string session)
    {
        var entry = EntryOf(StoredIndex, NoDeadline, session);

        return ConsulScriptedAnswer.Stored(entry);
    }

    private static ConsulScriptedAnswer VacantAt(ulong index) =>
        ConsulScriptedAnswer.NotFound with
        {
            Index = index,
        };

    private static ConsulScriptedAnswer Created()
    {
        var entry = new ConsulKvEntry { Key = RolePath, CreateIndex = CreatedIndex };

        return ConsulScriptedAnswer.AppliedWith(entry);
    }

    private static ConsulScriptedAnswer Foreigner()
    {
        var entry = new ConsulKvEntry
        {
            Key = RolePath,
            Value = Foreign,
            CreateIndex = StoredIndex,
            ModifyIndex = StoredIndex,
        };

        return ConsulScriptedAnswer.Stored(entry);
    }

    private static ValueTask<ElectionResult> TryLeadAsync(
        ConsulElectionService service,
        LeaseTerms terms,
        CancellationToken cancellationToken
    ) => service.TryLeadAsync(Role, Data, terms, null, cancellationToken);

    private ConsulElectionService CreateService(ConsulScriptedHandler handler)
    {
        var store = ConsulScriptedServers.CreateStore(Scope, handler, Time);
        var tokens = new ConsulFixedTokens(Owner);
        var watches = ConsulScriptedServers.CreateWatches(store);

        return new ConsulElectionService(store, tokens, watches);
    }

    private IAsyncEnumerator<ElectionView> Watch(ConsulScriptedHandler handler)
    {
        var service = CreateService(handler);

        return service
            .WatchAsync(Role, null, TestContext.Current.CancellationToken)
            .GetAsyncEnumerator(TestContext.Current.CancellationToken);
    }

    private async ValueTask<(
        ArgumentException Exception,
        ConsulScriptedHandler Handler
    )> TryLeadOneByteOverTheLimitAsync(CancellationToken cancellationToken)
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);
        var value = new byte[CoordinationLimits.MaxValueLength + 1];

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.TryLeadAsync(Role, value, Expiring, null, cancellationToken).AsTask()
        );

        return (exception, handler);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullStore_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = ConsulScriptedServers.CreateStore(Scope, handler, Time);
        var tokens = new ConsulFixedTokens(Owner);
        var watches = ConsulScriptedServers.CreateWatches(store);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulElectionService(null!, tokens, watches)
        );

        Assert.Equal("store", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullTokens_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = ConsulScriptedServers.CreateStore(Scope, handler, Time);
        var watches = ConsulScriptedServers.CreateWatches(store);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulElectionService(store, null!, watches)
        );

        Assert.Equal("tokens", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullWatches_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = ConsulScriptedServers.CreateStore(Scope, handler, Time);
        var tokens = new ConsulFixedTokens(Owner);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulElectionService(store, tokens, null!)
        );

        Assert.Equal("watches", exception.ParamName);
    }

    #endregion

    #region TryLeadAsync Tests

    [Fact]
    public async Task TryLeadAsync_NullRole_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .TryLeadAsync(null!, Data, Expiring, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("role", exception.ParamName);
    }

    [Fact]
    public async Task TryLeadAsync_NullTerms_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .TryLeadAsync(Role, Data, null!, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("terms", exception.ParamName);
    }

    [Fact]
    public async Task TryLeadAsync_ValueOneByteOverTheLimit_ThrowsForTheValue()
    {
        var (exception, _) = await TryLeadOneByteOverTheLimitAsync(
            TestContext.Current.CancellationToken
        );

        Assert.Equal("value", exception.ParamName);
    }

    [Fact]
    public async Task TryLeadAsync_ValueOneByteOverTheLimit_ThrowsTheValueMessageWithoutARequest()
    {
        var (exception, handler) = await TryLeadOneByteOverTheLimitAsync(
            TestContext.Current.CancellationToken
        );

        Assert.StartsWith(
            ConsulCall.ValueTooLongMessage,
            exception.Message,
            StringComparison.Ordinal
        );
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task TryLeadAsync_ValueAtTheLimit_Leads()
    {
        var created = Created();
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, created);
        var service = CreateService(handler);
        var value = new byte[CoordinationLimits.MaxValueLength];

        var result = await service.TryLeadAsync(
            Role,
            value,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.True(result.IsElected);
        Assert.Equal(CoordinationLimits.MaxValueLength, result.Leadership?.Leader.Value.Length);
    }

    [Fact]
    public async Task TryLeadAsync_OptionsWithAnExtension_ThrowsUnsupportedWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .TryLeadAsync(
                    Role,
                    Data,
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
    public async Task TryLeadAsync_SessionTheProviderNeverIssued_ReturnsSessionEndedWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);
        var session = new SessionId(OtherKeyspace, SessionText);
        var terms = LeaseTerms.ForSession(session);

        var result = await TryLeadAsync(service, terms, TestContext.Current.CancellationToken);

        Assert.Same(ElectionResult.SessionEnded, result);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task TryLeadAsync_VacantRole_ReadsItsKeyConsistentlyFirst()
    {
        var created = Created();
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, created);
        var service = CreateService(handler);

        await TryLeadAsync(service, Expiring, TestContext.Current.CancellationToken);

        Assert.Equal(ReadRoute, handler.Requests[0].Target);
    }

    [Fact]
    public async Task TryLeadAsync_VacantRole_ElectsTheCallerWithTheCreateIndexAsTheTerm()
    {
        var created = Created();
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, created);
        var service = CreateService(handler);

        var result = await TryLeadAsync(service, Expiring, TestContext.Current.CancellationToken);

        Assert.Equal(ElectionStatus.Elected, result.Status);
        Assert.Equal(CreatedTerm, result.Leadership?.Leader.Term);
    }

    [Fact]
    public async Task TryLeadAsync_VacantRole_ReturnsTheDrawnOwnerTokenAndTheTerms()
    {
        var created = Created();
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, created);
        var service = CreateService(handler);

        var result = await TryLeadAsync(service, Expiring, TestContext.Current.CancellationToken);

        Assert.Equal(Owner, result.Leadership?.Owner);
        Assert.Same(Expiring, result.Leadership?.Terms);
    }

    [Fact]
    public async Task TryLeadAsync_VacantRole_ReturnsTheLeadersRoleAndValue()
    {
        var created = Created();
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, created);
        var service = CreateService(handler);

        var result = await TryLeadAsync(service, Expiring, TestContext.Current.CancellationToken);

        var leader = result.Leadership?.Leader;
        var value = leader?.Value.ToArray();
        Assert.Equal(Role, leader?.Role);
        Assert.Equal(Data, value);
    }

    [Fact]
    public async Task TryLeadAsync_VacantRole_ChecksThatTheKeyIsAbsent()
    {
        var created = Created();
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, created);
        var service = CreateService(handler);

        await TryLeadAsync(service, Expiring, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.CheckNotExists, operations[0].Verb);
        Assert.Equal(RolePath, operations[0].Key);
    }

    [Fact]
    public async Task TryLeadAsync_VacantRole_WritesTheOwnerAndTheValueInTheKey()
    {
        var expected = ConsulStates.WriteGrant(Role, Owner, Data);
        var created = Created();
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, created);
        var service = CreateService(handler);

        await TryLeadAsync(service, Expiring, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(RolePath, operations[1].Key);
        Assert.Equal(expected, operations[1].Value);
    }

    [Fact]
    public async Task TryLeadAsync_LiveLeader_ReturnsLedWithoutATransaction()
    {
        var live = LeaderAt(StoredIndex, LiveDeadline);
        var handler = new ConsulScriptedHandler(live);
        var service = CreateService(handler);

        var result = await TryLeadAsync(service, Expiring, TestContext.Current.CancellationToken);

        Assert.Same(ElectionResult.Led, result);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task TryLeadAsync_KeyThatAnotherSessionHolds_ReturnsLed()
    {
        var held = HeldBy(OtherSessionText);
        var handler = new ConsulScriptedHandler(held);
        var service = CreateService(handler);

        var result = await TryLeadAsync(service, Bound, TestContext.Current.CancellationToken);

        Assert.Same(ElectionResult.Led, result);
    }

    [Fact]
    public async Task TryLeadAsync_KeyThatTheSessionHolds_ReturnsItsLeadershipWithTheValueItHolds()
    {
        var held = HeldBy(SessionText);
        var handler = new ConsulScriptedHandler(held);
        var service = CreateService(handler);

        var result = await TryLeadAsync(service, Bound, TestContext.Current.CancellationToken);

        var leadership = result.Leadership;
        var value = leadership?.Leader.Value.ToArray();
        Assert.True(result.IsElected);
        Assert.Equal(StoredTerm, leadership?.Leader.Term);
        Assert.Equal(StoredOwner, leadership?.Owner);
        Assert.Equal(StoredData, value);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task TryLeadAsync_SessionEnded_ReturnsSessionEnded()
    {
        var ended = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, ended);
        var service = CreateService(handler);

        var result = await TryLeadAsync(service, Bound, TestContext.Current.CancellationToken);

        Assert.Same(ElectionResult.SessionEnded, result);
    }

    [Fact]
    public async Task TryLeadAsync_LockRefused_ReturnsLed()
    {
        var refused = ConsulScriptedAnswer.RolledBack(2);
        var handler = new ConsulScriptedHandler(
            ConsulScriptedAnswer.NotFound,
            refused,
            ConsulScriptedAnswer.NotFound
        );
        var service = CreateService(handler);

        var result = await TryLeadAsync(service, Bound, TestContext.Current.CancellationToken);

        Assert.Same(ElectionResult.Led, result);
    }

    [Fact]
    public async Task TryLeadAsync_HeldKeyWithAValueOverTheLimit_ThrowsUnavailable()
    {
        var oversized = new byte[CoordinationLimits.MaxValueLength + 1];
        var value = ConsulStates.WriteGrant(Role, StoredOwner, oversized);
        var entry = new ConsulKvEntry
        {
            Key = RolePath,
            Value = value,
            Session = SessionText,
            CreateIndex = StoredIndex,
            ModifyIndex = StoredIndex,
        };
        var held = ConsulScriptedAnswer.Stored(entry);
        var handler = new ConsulScriptedHandler(held);
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            TryLeadAsync(service, Bound, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
    }

    #endregion

    #region RenewAsync Tests

    [Fact]
    public async Task RenewAsync_NullLeadership_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .RenewAsync(null!, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("leadership", exception.ParamName);
    }

    [Fact]
    public async Task RenewAsync_NullTimeToLive_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .RenewAsync(Leadership, null!, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    [Fact]
    public async Task RenewAsync_LeadershipBoundToASession_ThrowsForTheLeadership()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service
                .RenewAsync(
                    BoundLeadership,
                    TimeToLive,
                    null,
                    TestContext.Current.CancellationToken
                )
                .AsTask()
        );

        Assert.Equal("leadership", exception.ParamName);
    }

    [Fact]
    public async Task RenewAsync_LeadershipBoundToASession_ThrowsTheBoundRenewalMessageWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service
                .RenewAsync(
                    BoundLeadership,
                    TimeToLive,
                    null,
                    TestContext.Current.CancellationToken
                )
                .AsTask()
        );

        Assert.StartsWith(
            ConsulGrantor.BoundRenewalMessage,
            exception.Message,
            StringComparison.Ordinal
        );
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task RenewAsync_OptionsWithAnExtension_ThrowsUnsupportedWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .RenewAsync(
                    Leadership,
                    TimeToLive,
                    WithExtension,
                    TestContext.Current.CancellationToken
                )
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task RenewAsync_LeadershipHolds_ReturnsTrue()
    {
        var live = LeaderAt(StoredIndex, LiveDeadline);
        var handler = new ConsulScriptedHandler(live, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        var renewed = await service.RenewAsync(
            Leadership,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.True(renewed);
    }

    [Fact]
    public async Task RenewAsync_LeadershipHolds_KeepsTheLeadersValue()
    {
        var expected = ConsulStates.WriteGrant(Role, StoredOwner, StoredData);
        var live = LeaderAt(StoredIndex, LiveDeadline);
        var handler = new ConsulScriptedHandler(live, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.RenewAsync(
            Leadership,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(RolePath, operations[1].Key);
        Assert.Equal(expected, operations[1].Value);
    }

    [Fact]
    public async Task RenewAsync_LeadershipEnded_ReturnsFalse()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        var renewed = await service.RenewAsync(
            Leadership,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.False(renewed);
    }

    #endregion

    #region ResignAsync Tests

    [Fact]
    public async Task ResignAsync_NullLeadership_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.ResignAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("leadership", exception.ParamName);
    }

    [Fact]
    public async Task ResignAsync_OptionsWithAnExtension_ThrowsUnsupportedWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .ResignAsync(Leadership, WithExtension, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ResignAsync_Leading_ChecksTheIndexOfTheKeyFirst()
    {
        var live = LeaderAt(StoredIndex, LiveDeadline);
        var handler = new ConsulScriptedHandler(live, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.ResignAsync(Leadership, null, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.CheckIndex, operations[0].Verb);
        Assert.Equal(StoredIndex, operations[0].Index);
    }

    [Fact]
    public async Task ResignAsync_Leading_DeletesTheKey()
    {
        var live = LeaderAt(StoredIndex, LiveDeadline);
        var handler = new ConsulScriptedHandler(live, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.ResignAsync(Leadership, null, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(2, operations.Length);
        Assert.Equal(ConsulTxnKv.Verbs.Delete, operations[1].Verb);
        Assert.Equal(RolePath, operations[1].Key);
    }

    [Fact]
    public async Task ResignAsync_Leading_ReturnsTrue()
    {
        var live = LeaderAt(StoredIndex, LiveDeadline);
        var handler = new ConsulScriptedHandler(live, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        var resigned = await service.ResignAsync(
            Leadership,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.True(resigned);
    }

    [Fact]
    public async Task ResignAsync_NoLongerLeading_ReturnsFalseWithoutATransaction()
    {
        var later = LeaderAt(LaterIndex, LiveDeadline);
        var handler = new ConsulScriptedHandler(later);
        var service = CreateService(handler);

        var resigned = await service.ResignAsync(
            Leadership,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.False(resigned);
        Assert.Single(handler.Requests);
    }

    #endregion

    #region ReadAsync Tests

    [Fact]
    public async Task ReadAsync_NullRole_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.ReadAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("role", exception.ParamName);
    }

    [Fact]
    public async Task ReadAsync_OptionsWithAnExtension_ThrowsUnsupportedWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service.ReadAsync(Role, WithExtension, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ReadAsync_Role_ReadsItsKeyConsistently()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        await service.ReadAsync(Role, null, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(ReadRoute, request.Target);
    }

    [Fact]
    public async Task ReadAsync_VacantRole_ReturnsNoLeader()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        var view = await service.ReadAsync(Role, null, TestContext.Current.CancellationToken);

        Assert.Equal(Role, view.Role);
        Assert.Null(view.Leader);
    }

    [Fact]
    public async Task ReadAsync_Leader_ReturnsItsTermAndValue()
    {
        var live = LeaderAt(StoredIndex, LiveDeadline);
        var handler = new ConsulScriptedHandler(live);
        var service = CreateService(handler);

        var view = await service.ReadAsync(Role, null, TestContext.Current.CancellationToken);

        var value = view.Leader?.Value.ToArray();
        Assert.Equal(StoredTerm, view.Leader?.Term);
        Assert.Equal(StoredData, value);
    }

    [Fact]
    public async Task ReadAsync_LeaderPastItsDeadline_ReturnsNoLeader()
    {
        var past = LeaderAt(StoredIndex, PastDeadline);
        var handler = new ConsulScriptedHandler(past);
        var service = CreateService(handler);

        var view = await service.ReadAsync(Role, null, TestContext.Current.CancellationToken);

        Assert.Null(view.Leader);
    }

    [Fact]
    public async Task ReadAsync_KeyTheProviderDidNotWrite_ThrowsUnavailable()
    {
        var foreign = Foreigner();
        var handler = new ConsulScriptedHandler(foreign);
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service.ReadAsync(Role, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
    }

    #endregion

    #region WatchAsync Tests

    [Fact]
    public void WatchAsync_NullRole_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            service.WatchAsync(null!, null, TestContext.Current.CancellationToken)
        );

        Assert.Equal("role", exception.ParamName);
    }

    [Fact]
    public void WatchAsync_OptionsWithAnExtension_ThrowsUnsupportedWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = Assert.Throws<CoordinationException>(() =>
            service.WatchAsync(Role, WithExtension, TestContext.Current.CancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task WatchAsync_Started_ReadsTheKeyConsistently()
    {
        var live = LeaderAt(StoredIndex, NoDeadline);
        var handler = new ConsulScriptedHandler(live);
        await using var stream = Watch(handler);

        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(ReadRoute, request.Target);
    }

    [Fact]
    public async Task WatchAsync_Started_YieldsTheCurrentLeaderFirst()
    {
        var live = LeaderAt(StoredIndex, NoDeadline);
        var handler = new ConsulScriptedHandler(live);
        await using var stream = Watch(handler);

        var first = await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        Assert.Equal(Role, first.Role);
        Assert.Equal(StoredTerm, first.Leader?.Term);
    }

    [Fact]
    public async Task WatchAsync_StartedWithALeaderPastItsDeadline_YieldsAVacancyFirst()
    {
        var past = LeaderAt(StoredIndex, PastDeadline);
        var handler = new ConsulScriptedHandler(past);
        await using var stream = Watch(handler);

        var first = await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        Assert.Null(first.Leader);
    }

    [Fact]
    public async Task WatchAsync_LeaderElected_YieldsItsTerm()
    {
        var vacant = VacantAt(StoredIndex);
        var elected = LeaderAt(LaterIndex, NoDeadline);
        var handler = new ConsulScriptedHandler(vacant, elected);
        await using var stream = Watch(handler);
        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        var view = await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        Assert.Equal(LaterTerm, view.Leader?.Term);
    }

    [Fact]
    public async Task WatchAsync_LeaderResigns_YieldsAVacancy()
    {
        var live = LeaderAt(StoredIndex, NoDeadline);
        var vacant = VacantAt(LaterIndex);
        var handler = new ConsulScriptedHandler(live, vacant);
        await using var stream = Watch(handler);
        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        var view = await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        Assert.Null(view.Leader);
    }

    [Fact]
    public async Task WatchAsync_SameTermAtALaterIndex_YieldsNothingForIt()
    {
        var live = LeaderAt(StoredIndex, NoDeadline);
        var renewedEntry = EntryOf(StoredIndex, NoDeadline, null);
        var renewed = ConsulScriptedAnswer.Stored(renewedEntry) with { Index = CreatedIndex };
        var later = LeaderAt(LaterIndex, NoDeadline);
        var handler = new ConsulScriptedHandler(live, renewed, later);
        await using var stream = Watch(handler);
        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        var view = await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        Assert.Equal(LaterTerm, view.Leader?.Term);
    }

    [Fact]
    public async Task WatchAsync_LeaderPastItsDeadline_YieldsAVacancy()
    {
        var live = LeaderAt(StoredIndex, Deadline);
        var handler = new ConsulScriptedHandler(live, ConsulScriptedAnswer.Unanswered);
        await using var stream = Watch(handler);
        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);
        var next = ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken).AsTask();
        await handler.Holding;

        Time.Advance(PastTheDeadline);
        var view = await next;

        Assert.Null(view.Leader);
    }

    [Fact]
    public async Task WatchAsync_TokenCanceledWhileTheNextReadWaits_EndsWithACancellation()
    {
        var live = LeaderAt(StoredIndex, NoDeadline);
        var handler = new ConsulScriptedHandler(live, ConsulScriptedAnswer.Unanswered);
        var service = CreateService(handler);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        await using var stream = service
            .WatchAsync(Role, null, source.Token)
            .GetAsyncEnumerator(source.Token);
        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);
        var next = ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken).AsTask();
        await handler.Holding;

        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next);
    }

    [Fact]
    public async Task WatchAsync_KeyTheProviderDidNotWrite_ThrowsUnavailable()
    {
        var foreign = Foreigner();
        var handler = new ConsulScriptedHandler(foreign);
        await using var stream = Watch(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
    }

    #endregion
}
