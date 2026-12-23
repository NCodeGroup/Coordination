// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Ownership.Tests;

public sealed class ConsulSemaphoreServiceTests : IDisposable
{
    private const string SessionText = "0ddbea7d-4e4a-8513-5874-b4f82890d678";

    private const string CapacityPath = "ncode-coordination/prod/ttcell/_m/tsem/_capacity/";

    private const string FirstSlotPath = "ncode-coordination/prod/ttcell/_m/tsem/_0/";

    private const string SecondSlotPath = "ncode-coordination/prod/ttcell/_m/tsem/_1/";

    private const string ReadRoute =
        "/v1/kv/ncode-coordination/prod/ttcell/_m/tsem/_?recurse&consistent";

    private const string BlockingRoute =
        "/v1/kv/ncode-coordination/prod/ttcell/_m/tsem/_?recurse&index=1&wait=50000ms";

    private const string SlotReadRoute =
        "/v1/kv/ncode-coordination/prod/ttcell/_m/tsem/_1/?consistent";

    private const string CapacityMessage = "A semaphore's capacity is from 1 to 1,024.";

    private const int One = 1;

    private const int Two = 2;

    private const ulong CapacityIndex = 5;

    private const ulong StoredIndex = 7;

    private const ulong CreatedIndex = 9;

    private const ulong NoDeadline = 0;

    private const ulong PastDeadline = 1_767_225_599_000;

    private const ulong LiveDeadline = 1_767_229_200_000;

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static Keyspace OtherKeyspace { get; } = new("prod", "other");

    private static CoordinationKey Resource { get; } = Keyspace.CreateKey("sem");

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

    private static SemaphoreGrant Grant { get; } = new(Resource, One, StoredToken, Owner, Expiring);

    private static SemaphoreGrant BoundGrant { get; } =
        new(Resource, One, StoredToken, Owner, Bound);

    private static OperationOptions WithExtension { get; } =
        new()
        {
            Extensions = ImmutableDictionary<string, string>.Empty.Add("consul.unknown", "on"),
        };

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private static ConsulKvEntry CapacityOf(long capacity) =>
        new()
        {
            Key = CapacityPath,
            Value = ConsulStates.WriteCount(Resource, capacity),
            ModifyIndex = CapacityIndex,
        };

    private static ConsulKvEntry SlotOf(string path, ulong deadline, string? session)
    {
        var value = ConsulStates.WriteGrant(Resource, StoredOwner, ReadOnlyMemory<byte>.Empty);

        return new ConsulKvEntry
        {
            Key = path,
            Value = value,
            Flags = deadline,
            Session = session,
            CreateIndex = StoredIndex,
            ModifyIndex = StoredIndex,
        };
    }

    private static ConsulScriptedAnswer Created(string path)
    {
        var entry = new ConsulKvEntry { Key = path, CreateIndex = CreatedIndex };

        return ConsulScriptedAnswer.AppliedWith(entry);
    }

    private ConsulSemaphoreService CreateService(ConsulScriptedHandler handler)
    {
        var time = new FakeTimeProvider(Start);
        var store = ConsulScriptedServers.CreateStore(Scope, handler, time);
        var tokens = new ConsulFixedTokens(Owner);

        return new ConsulSemaphoreService(store, tokens);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullStore_Throws()
    {
        var tokens = new ConsulFixedTokens(Owner);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulSemaphoreService(null!, tokens)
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
            new ConsulSemaphoreService(store, null!)
        );

        Assert.Equal("tokens", exception.ParamName);
    }

    #endregion

    #region CapacityMessage Property Tests

    [Fact]
    public void CapacityMessage_Always_NamesTheLargestCapacity()
    {
        Assert.Equal(CapacityMessage, ConsulSemaphoreService.CapacityMessage);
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
                .TryAcquireAsync(null!, One, Expiring, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("resource", exception.ParamName);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(CoordinationLimits.MaxSemaphoreCapacity + 1)]
    public async Task TryAcquireAsync_CapacityOutOfItsRange_ThrowsForTheCapacity(int capacity)
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            service
                .TryAcquireAsync(
                    Resource,
                    capacity,
                    Expiring,
                    null,
                    TestContext.Current.CancellationToken
                )
                .AsTask()
        );

        Assert.Equal("capacity", exception.ParamName);
    }

    [Fact]
    public async Task TryAcquireAsync_CapacityOutOfItsRange_ThrowsTheCapacityMessage()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            service
                .TryAcquireAsync(Resource, 0, Expiring, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.StartsWith(CapacityMessage, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TryAcquireAsync_NullTerms_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .TryAcquireAsync(Resource, One, null!, null, TestContext.Current.CancellationToken)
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
                    One,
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
            One,
            terms,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(SemaphoreAcquireResult.SessionEnded, result);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task TryAcquireAsync_Semaphore_ReadsItsKeysInOneConsistentRecursiveRead()
    {
        var created = Created(FirstSlotPath);
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, created);
        var service = CreateService(handler);

        await service.TryAcquireAsync(
            Resource,
            Two,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(ReadRoute, handler.Requests[0].Target);
    }

    [Fact]
    public async Task TryAcquireAsync_NothingAcquired_ReturnsTheFirstSlotWithItsCreateIndexAsTheFencingToken()
    {
        var created = Created(FirstSlotPath);
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, created);
        var service = CreateService(handler);

        var result = await service.TryAcquireAsync(
            Resource,
            Two,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(0, result.Grant?.Slot);
        Assert.Equal(CreatedToken, result.Grant?.FencingToken);
    }

    [Theory]
    [InlineData(One)]
    [InlineData(CoordinationLimits.MaxSemaphoreCapacity)]
    public async Task TryAcquireAsync_CapacityAtAnEndOfItsRange_ReturnsAGrant(int capacity)
    {
        var created = Created(FirstSlotPath);
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, created);
        var service = CreateService(handler);

        var result = await service.TryAcquireAsync(
            Resource,
            capacity,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.NotNull(result.Grant);
    }

    [Fact]
    public async Task TryAcquireAsync_NothingAcquired_ChecksThatTheCapacityKeyIsAbsent()
    {
        var created = Created(FirstSlotPath);
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, created);
        var service = CreateService(handler);

        await service.TryAcquireAsync(
            Resource,
            Two,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.CheckNotExists, operations[0].Verb);
        Assert.Equal(CapacityPath, operations[0].Key);
    }

    [Fact]
    public async Task TryAcquireAsync_NothingAcquired_WritesTheCapacityBeforeTheSlot()
    {
        var created = Created(FirstSlotPath);
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, created);
        var service = CreateService(handler);

        await service.TryAcquireAsync(
            Resource,
            Two,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        var operations = handler.Requests[1].KvOperations();
        var expected = ConsulStates.WriteCount(Resource, Two);
        Assert.Equal(ConsulTxnKv.Verbs.Set, operations[2].Verb);
        Assert.Equal(CapacityPath, operations[2].Key);
        Assert.Equal(expected, operations[2].Value);
        Assert.Equal(FirstSlotPath, operations[3].Key);
    }

    [Fact]
    public async Task TryAcquireAsync_FirstSlotHeld_ReturnsTheSecondSlot()
    {
        var capacity = CapacityOf(Two);
        var first = SlotOf(FirstSlotPath, LiveDeadline, null);
        var stored = ConsulScriptedAnswer.Stored(capacity, first);
        var created = Created(SecondSlotPath);
        var handler = new ConsulScriptedHandler(stored, created);
        var service = CreateService(handler);

        var result = await service.TryAcquireAsync(
            Resource,
            Two,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(One, result.Grant?.Slot);
    }

    [Fact]
    public async Task TryAcquireAsync_CapacityKeyStored_ChecksItsIndex()
    {
        var capacity = CapacityOf(Two);
        var first = SlotOf(FirstSlotPath, LiveDeadline, null);
        var stored = ConsulScriptedAnswer.Stored(capacity, first);
        var created = Created(SecondSlotPath);
        var handler = new ConsulScriptedHandler(stored, created);
        var service = CreateService(handler);

        await service.TryAcquireAsync(
            Resource,
            Two,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.CheckIndex, operations[0].Verb);
        Assert.Equal(CapacityIndex, operations[0].Index);
    }

    [Fact]
    public async Task TryAcquireAsync_SlotPastItsDeadline_ReplacesItWithADeleteCasOfItsIndex()
    {
        var capacity = CapacityOf(One);
        var first = SlotOf(FirstSlotPath, PastDeadline, null);
        var stored = ConsulScriptedAnswer.Stored(capacity, first);
        var created = Created(FirstSlotPath);
        var handler = new ConsulScriptedHandler(stored, created);
        var service = CreateService(handler);

        await service.TryAcquireAsync(
            Resource,
            One,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.DeleteCas, operations[1].Verb);
        Assert.Equal(StoredIndex, operations[1].Index);
    }

    [Fact]
    public async Task TryAcquireAsync_AnotherCapacityWithoutALiveSlot_AcquiresTheFirstSlot()
    {
        var capacity = CapacityOf(One);
        var first = SlotOf(FirstSlotPath, PastDeadline, null);
        var stored = ConsulScriptedAnswer.Stored(capacity, first);
        var created = Created(FirstSlotPath);
        var handler = new ConsulScriptedHandler(stored, created);
        var service = CreateService(handler);

        var result = await service.TryAcquireAsync(
            Resource,
            Two,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(0, result.Grant?.Slot);
    }

    [Fact]
    public async Task TryAcquireAsync_AnotherCapacityWithALiveSlot_ReturnsCapacityConflictWithoutATransaction()
    {
        var capacity = CapacityOf(Two);
        var first = SlotOf(FirstSlotPath, LiveDeadline, null);
        var stored = ConsulScriptedAnswer.Stored(capacity, first);
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);

        var result = await service.TryAcquireAsync(
            Resource,
            One,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(SemaphoreAcquireResult.CapacityConflict, result);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task TryAcquireAsync_SlotOfTheSameSession_ReturnsItsGrantWithoutATransaction()
    {
        var capacity = CapacityOf(Two);
        var second = SlotOf(SecondSlotPath, NoDeadline, SessionText);
        var stored = ConsulScriptedAnswer.Stored(capacity, second);
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);

        var result = await service.TryAcquireAsync(
            Resource,
            Two,
            Bound,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(One, result.Grant?.Slot);
        Assert.Equal(StoredToken, result.Grant?.FencingToken);
        Assert.Equal(StoredOwner, result.Grant?.Owner);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task TryAcquireAsync_EverySlotHeld_ReturnsFullWithoutATransaction()
    {
        var capacity = CapacityOf(One);
        var first = SlotOf(FirstSlotPath, LiveDeadline, null);
        var stored = ConsulScriptedAnswer.Stored(capacity, first);
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);

        var result = await service.TryAcquireAsync(
            Resource,
            One,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(SemaphoreAcquireResult.Full, result);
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
            One,
            Bound,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(SemaphoreAcquireResult.SessionEnded, result);
    }

    [Fact]
    public async Task TryAcquireAsync_LockRefused_ReturnsFull()
    {
        var refused = ConsulScriptedAnswer.RolledBack(4);
        var handler = new ConsulScriptedHandler(
            ConsulScriptedAnswer.NotFound,
            refused,
            ConsulScriptedAnswer.NotFound
        );
        var service = CreateService(handler);

        var result = await service.TryAcquireAsync(
            Resource,
            One,
            Bound,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(SemaphoreAcquireResult.Full, result);
    }

    [Fact]
    public async Task TryAcquireAsync_SlotTakenBeforeTheTransaction_ReadsTheSemaphoreAgain()
    {
        var changed = ConsulScriptedAnswer.RolledBack(1);
        var capacity = CapacityOf(One);
        var first = SlotOf(FirstSlotPath, LiveDeadline, null);
        var stored = ConsulScriptedAnswer.Stored(capacity, first);
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, changed, stored);
        var service = CreateService(handler);

        var result = await service.TryAcquireAsync(
            Resource,
            One,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(SemaphoreAcquireResult.Full, result);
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

        Assert.StartsWith(
            ConsulGrantor.BoundRenewalMessage,
            exception.Message,
            StringComparison.Ordinal
        );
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
    public async Task RenewAsync_Grant_ReadsItsSlotsKey()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        await service.RenewAsync(Grant, TimeToLive, null, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(SlotReadRoute, request.Target);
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
    public async Task RenewAsync_SlotOfAnotherOwner_ReturnsFalseWithoutAWrite()
    {
        var slot = SlotOf(SecondSlotPath, LiveDeadline, null);
        var stored = ConsulScriptedAnswer.Stored(slot);
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);

        var renewed = await service.RenewAsync(
            Grant,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.False(renewed);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task RenewAsync_SlotThatHoldsTheGrant_ReturnsTrue()
    {
        var value = ConsulStates.WriteGrant(Resource, Owner, ReadOnlyMemory<byte>.Empty);
        var slot = new ConsulKvEntry
        {
            Key = SecondSlotPath,
            Value = value,
            Flags = LiveDeadline,
            CreateIndex = StoredIndex,
            ModifyIndex = StoredIndex,
        };
        var stored = ConsulScriptedAnswer.Stored(slot);
        var handler = new ConsulScriptedHandler(stored, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        var renewed = await service.RenewAsync(
            Grant,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.True(renewed);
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

    [Fact]
    public async Task ReleaseAsync_SlotOfAnotherOwner_ReturnsFalseWithoutAWrite()
    {
        var slot = SlotOf(SecondSlotPath, LiveDeadline, null);
        var stored = ConsulScriptedAnswer.Stored(slot);
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);

        var released = await service.ReleaseAsync(
            Grant,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.False(released);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task ReleaseAsync_SlotThatHoldsTheGrant_ReturnsTrueAndDeletesItsKey()
    {
        var value = ConsulStates.WriteGrant(Resource, Owner, ReadOnlyMemory<byte>.Empty);
        var slot = new ConsulKvEntry
        {
            Key = SecondSlotPath,
            Value = value,
            Session = SessionText,
            CreateIndex = StoredIndex,
            ModifyIndex = StoredIndex,
        };
        var stored = ConsulScriptedAnswer.Stored(slot);
        var handler = new ConsulScriptedHandler(stored, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        var released = await service.ReleaseAsync(
            BoundGrant,
            null,
            TestContext.Current.CancellationToken
        );

        var operations = handler.Requests[1].KvOperations();
        Assert.True(released);
        Assert.Equal(ConsulTxnKv.Verbs.Delete, operations[1].Verb);
        Assert.Equal(SecondSlotPath, operations[1].Key);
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
    public async Task WaitForReleaseAsync_NothingAcquired_CompletesAfterOneConsistentRecursiveRead()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        await service.WaitForReleaseAsync(Resource, null, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(ReadRoute, request.Target);
    }

    [Fact]
    public async Task WaitForReleaseAsync_EverySlotHeldBySessions_WaitsInABlockingReadUntilASlotIsFree()
    {
        var capacity = CapacityOf(One);
        var first = SlotOf(FirstSlotPath, NoDeadline, SessionText);
        var full = ConsulScriptedAnswer.Stored(capacity, first);
        var free = ConsulScriptedAnswer.Stored(capacity);
        var handler = new ConsulScriptedHandler(full, free);
        var service = CreateService(handler);

        await service.WaitForReleaseAsync(Resource, null, TestContext.Current.CancellationToken);

        var requests = handler.Requests;
        Assert.Equal(2, requests.Count);
        Assert.Equal(BlockingRoute, requests[1].Target);
    }

    #endregion
}
