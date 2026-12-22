// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Records.Tests;

public sealed class ConsulRecordServiceTests : IDisposable
{
    private const string RecordPath = "ncode-coordination/prod/ttcell/_r/tcfg/";

    private const string KeyspacePath = "ncode-coordination/prod/ttcell/";

    private const string ReadRoute = "/v1/kv/ncode-coordination/prod/ttcell/_r/tcfg/?consistent";

    private const string ListRoute =
        "/v1/kv/ncode-coordination/prod/ttcell/_r/tcfg/?recurse&consistent";

    private const int PageLimit = 10;

    private const string SessionText = "0ddbea7d-4e4a-8513-5874-b4f82890d678";

    private const string OtherSessionText = "1a5b9365-3088-a869-c00d-e43ed5a0143e";

    private const string MarkerPath =
        "ncode-coordination/prod/ttcell/_a/0ddbea7d-4e4a-8513-5874-b4f82890d678/";

    private const string ValueTooLongMessage = "A value has at most 65,536 bytes.";

    private const string UnreadableMessage =
        "A value under the provider's key prefix in Consul isn't one the provider wrote, so the operation stopped.";

    private const ulong RecordIndex = 7;

    private const ulong ChangedIndex = 8;

    private const ulong WrittenIndex = 9;

    private const ulong NoDeadline = 0;

    private const ulong PastDeadline = 1_767_225_599_000;

    private const ulong LiveDeadline = 1_767_229_200_000;

    private const ulong WrittenDeadline = 1_767_225_660_000;

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static CoordinationKey Key { get; } = Keyspace.CreateKey("cfg");

    private static CoordinationKey FirstKey { get; } = Keyspace.CreateKey("cfg", "a");

    private static CoordinationKey SecondKey { get; } = Keyspace.CreateKey("cfg", "b");

    private static ConsulKeys Keys { get; } = new(ConsulTestScope.KeyPrefix);

    private static Revision Expected { get; } = new((long)RecordIndex);

    private static Revision ChangedRevision { get; } = new((long)ChangedIndex);

    private static Revision WrittenRevision { get; } = new((long)WrittenIndex);

    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static TimeSpan Minute { get; } = TimeSpan.FromMinutes(1);

    private static TimeToLive TimeToLive { get; } = new(Minute);

    private static RecordLifetime Expiring { get; } = RecordLifetime.ForTimeToLive(TimeToLive);

    private static SessionId Session { get; } = new(Keyspace, SessionText);

    private static RecordLifetime Bound { get; } = RecordLifetime.ForSession(Session);

    private static SessionId ForeignSession { get; } = new(Keyspace, "s1");

    private static RecordLifetime ForeignBound { get; } = RecordLifetime.ForSession(ForeignSession);

    private static byte[] Value { get; } = [1, 2];

    private static byte[] TooLong { get; } = new byte[CoordinationLimits.MaxValueLength + 1];

    private static RecordPageRequest FirstPage { get; } = new(PageLimit);

    private static RecordPageRequest SingleRecordPage { get; } = new(1);

    private static RecordPageRequest ForeignPage { get; } =
        new(PageLimit) { ContinuationToken = "abc" };

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private static ConsulKvEntry EntryOf(CoordinationKey key, ulong deadline, ulong index)
    {
        var path = Keys.ForKey(key, ConsulKeys.Records);
        var value = ConsulStates.WriteRecord(key, Value);

        return new ConsulKvEntry
        {
            Key = path,
            Value = value,
            Flags = deadline,
            ModifyIndex = index,
        };
    }

    private static ConsulScriptedAnswer Stored(ulong deadline, ulong index)
    {
        var entry = EntryOf(Key, deadline, index);

        return ConsulScriptedAnswer.Stored(entry);
    }

    private static ConsulScriptedAnswer StoredHeldBy(string session)
    {
        var entry = EntryOf(Key, NoDeadline, RecordIndex);
        var held = new ConsulKvEntry
        {
            Key = entry.Key,
            Value = entry.Value,
            Flags = entry.Flags,
            ModifyIndex = entry.ModifyIndex,
            Session = session,
        };

        return ConsulScriptedAnswer.Stored(held);
    }

    private static ConsulScriptedAnswer Written()
    {
        var entry = new ConsulKvEntry { Key = RecordPath, ModifyIndex = WrittenIndex };

        return ConsulScriptedAnswer.AppliedWith(entry);
    }

    private static ConsulScriptedAnswer Foreign()
    {
        var entry = new ConsulKvEntry
        {
            Key = RecordPath,
            Value = Value,
            Flags = LiveDeadline,
            ModifyIndex = RecordIndex,
        };

        return ConsulScriptedAnswer.Stored(entry);
    }

    private static ConsulTxnKv[] OperationsOf(ConsulScriptedRequest request)
    {
        var operations = ConsulScriptedRequest.OperationsOf(request.Body);
        var kvs = new ConsulTxnKv[operations.Length];
        for (var position = 0; position < kvs.Length; position++)
        {
            kvs[position] = operations[position].Kv
                ?? throw new InvalidOperationException("The operation holds no key-value.");
        }

        return kvs;
    }

    private ConsulStore CreateStore(ConsulScriptedHandler handler)
    {
        var time = new FakeTimeProvider(Start);

        return ConsulScriptedServers.CreateStore(Scope, handler, time);
    }

    private ConsulRecordService CreateService(ConsulScriptedHandler handler)
    {
        var store = CreateStore(handler);

        return new ConsulRecordService(store);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullStore_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new ConsulRecordService(null!));

        Assert.Equal("store", exception.ParamName);
    }

    #endregion

    #region CreateAsync Tests

    [Fact]
    public async Task CreateAsync_NullKey_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .CreateAsync(null!, Value, Expiring, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public async Task CreateAsync_NullLifetime_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .CreateAsync(Key, Value, null!, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("lifetime", exception.ParamName);
    }

    [Fact]
    public async Task CreateAsync_ValueTooLong_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service
                .CreateAsync(Key, TooLong, Expiring, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("value", exception.ParamName);
    }

    [Fact]
    public async Task CreateAsync_ValueTooLong_ThrowsTheValueTooLongMessage()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service
                .CreateAsync(Key, TooLong, Expiring, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.StartsWith(ValueTooLongMessage, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateAsync_LifetimeOfASessionTheProviderNeverIssued_ReturnsSessionEndedWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var result = await service.CreateAsync(
            Key,
            Value,
            ForeignBound,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(RecordWriteResult.SessionEnded, result);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task CreateAsync_LifetimeOfASession_ReturnsTheIndexOfTheWriteAsItsRevision()
    {
        var written = Written();
        var handler = new ConsulScriptedHandler(written);
        var service = CreateService(handler);

        var result = await service.CreateAsync(
            Key,
            Value,
            Bound,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(WrittenRevision, result.Revision);
    }

    [Fact]
    public async Task CreateAsync_LifetimeOfASession_ChecksThatTheSessionHoldsItsMarkerFirst()
    {
        var written = Written();
        var handler = new ConsulScriptedHandler(written);
        var service = CreateService(handler);

        await service.CreateAsync(Key, Value, Bound, null, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        var operations = OperationsOf(request);
        Assert.Equal(ConsulTxnKv.Verbs.CheckSession, operations[0].Verb);
        Assert.Equal(MarkerPath, operations[0].Key);
        Assert.Equal(SessionText, operations[0].Session);
    }

    [Fact]
    public async Task CreateAsync_LifetimeOfASession_LocksTheKeyWithTheSessionAfterItsCheck()
    {
        var written = Written();
        var handler = new ConsulScriptedHandler(written);
        var service = CreateService(handler);

        await service.CreateAsync(Key, Value, Bound, null, TestContext.Current.CancellationToken);

        var operations = OperationsOf(handler.Requests[0]);
        Assert.Equal(ConsulTxnKv.Verbs.CheckNotExists, operations[1].Verb);
        Assert.Equal(ConsulTxnKv.Verbs.Lock, operations[2].Verb);
        Assert.Equal(RecordPath, operations[2].Key);
        Assert.Equal(SessionText, operations[2].Session);
    }

    [Fact]
    public async Task CreateAsync_LifetimeOfASession_WritesNoDeadlineAndNoExpiryEntry()
    {
        var written = Written();
        var handler = new ConsulScriptedHandler(written);
        var service = CreateService(handler);

        await service.CreateAsync(Key, Value, Bound, null, TestContext.Current.CancellationToken);

        var operations = OperationsOf(handler.Requests[0]);
        Assert.Equal(3, operations.Length);
        Assert.Equal(NoDeadline, operations[2].Flags);
    }

    [Fact]
    public async Task CreateAsync_SessionEnded_ReturnsSessionEnded()
    {
        var ended = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(ended);
        var service = CreateService(handler);

        var result = await service.CreateAsync(
            Key,
            Value,
            Bound,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(RecordWriteResult.SessionEnded, result);
    }

    [Fact]
    public async Task CreateAsync_LockRefused_ReturnsConflict()
    {
        var refused = ConsulScriptedAnswer.RolledBack(2);
        var handler = new ConsulScriptedHandler(refused, ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        var result = await service.CreateAsync(
            Key,
            Value,
            Bound,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(RecordWriteResult.Conflict, result);
    }

    [Fact]
    public async Task CreateAsync_LifetimeOfASessionOverAKeyPastItsDeadline_ReplacesItWithADeleteCasBeforeTheLock()
    {
        var existed = ConsulScriptedAnswer.RolledBack(1);
        var past = Stored(PastDeadline, RecordIndex);
        var written = Written();
        var handler = new ConsulScriptedHandler(existed, past, written);
        var service = CreateService(handler);

        await service.CreateAsync(Key, Value, Bound, null, TestContext.Current.CancellationToken);

        var operations = OperationsOf(handler.Requests[2]);
        Assert.Equal(ConsulTxnKv.Verbs.DeleteCas, operations[1].Verb);
        Assert.Equal(RecordIndex, operations[1].Index);
        Assert.Equal(ConsulTxnKv.Verbs.Lock, operations[2].Verb);
    }

    [Fact]
    public async Task CreateAsync_AbsentKey_ReturnsTheIndexOfTheWriteAsItsRevision()
    {
        var written = Written();
        var handler = new ConsulScriptedHandler(written);
        var service = CreateService(handler);

        var result = await service.CreateAsync(
            Key,
            Value,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.True(result.IsWritten);
        Assert.Equal(WrittenRevision, result.Revision);
    }

    [Fact]
    public async Task CreateAsync_AbsentKey_ChecksThatTheKeyIsAbsentFirst()
    {
        var written = Written();
        var handler = new ConsulScriptedHandler(written);
        var service = CreateService(handler);

        await service.CreateAsync(
            Key,
            Value,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        var request = Assert.Single(handler.Requests);
        var operations = OperationsOf(request);
        Assert.Equal(ConsulTxnKv.Verbs.CheckNotExists, operations[0].Verb);
        Assert.Equal(RecordPath, operations[0].Key);
    }

    [Fact]
    public async Task CreateAsync_TimeToLive_WritesTheDeadlineInTheFlags()
    {
        var written = Written();
        var handler = new ConsulScriptedHandler(written);
        var service = CreateService(handler);

        await service.CreateAsync(
            Key,
            Value,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        var request = Assert.Single(handler.Requests);
        var operations = OperationsOf(request);
        Assert.Equal(WrittenDeadline, operations[1].Flags);
    }

    [Fact]
    public async Task CreateAsync_TimeToLive_WritesTheExpiryEntryInTheBucketOfTheDeadline()
    {
        var written = Written();
        var handler = new ConsulScriptedHandler(written);
        var service = CreateService(handler);
        var bucket = ConsulDeadline.BucketOf(WrittenDeadline);
        var expected = ConsulKeys.ForExpiryEntry(KeyspacePath, bucket, RecordPath);

        await service.CreateAsync(
            Key,
            Value,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        var request = Assert.Single(handler.Requests);
        var operations = OperationsOf(request);
        Assert.Equal(expected, operations[2].Key);
    }

    [Fact]
    public async Task CreateAsync_TimeToLive_WritesTheKeyspacesRegistration()
    {
        var written = Written();
        var handler = new ConsulScriptedHandler(written);
        var store = CreateStore(handler);
        var service = new ConsulRecordService(store);
        var expected = store.Keys.ForRegistration(KeyspacePath);

        await service.CreateAsync(
            Key,
            Value,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        var request = Assert.Single(handler.Requests);
        var operations = OperationsOf(request);
        Assert.Equal(expected, operations[3].Key);
    }

    [Fact]
    public async Task CreateAsync_Persistent_WritesNoDeadline()
    {
        var written = Written();
        var handler = new ConsulScriptedHandler(written);
        var service = CreateService(handler);

        await service.CreateAsync(
            Key,
            Value,
            RecordLifetime.Persistent,
            null,
            TestContext.Current.CancellationToken
        );

        var request = Assert.Single(handler.Requests);
        var operations = OperationsOf(request);
        Assert.Equal(NoDeadline, operations[1].Flags);
    }

    [Fact]
    public async Task CreateAsync_Persistent_WritesNoExpiryEntry()
    {
        var written = Written();
        var handler = new ConsulScriptedHandler(written);
        var service = CreateService(handler);

        await service.CreateAsync(
            Key,
            Value,
            RecordLifetime.Persistent,
            null,
            TestContext.Current.CancellationToken
        );

        var request = Assert.Single(handler.Requests);
        var operations = OperationsOf(request);
        Assert.Equal(2, operations.Length);
    }

    [Fact]
    public async Task CreateAsync_Persistent_LeavesTheKeyspaceUnregistered()
    {
        var written = Written();
        var handler = new ConsulScriptedHandler(written);
        var store = CreateStore(handler);
        var service = new ConsulRecordService(store);
        List<ConsulTxnKv> operations = [];

        await service.CreateAsync(
            Key,
            Value,
            RecordLifetime.Persistent,
            null,
            TestContext.Current.CancellationToken
        );

        store.Expiry.AddRegistration(operations, KeyspacePath);
        Assert.Single(operations);
    }

    [Fact]
    public async Task CreateAsync_LiveKeyPresent_ReturnsConflict()
    {
        var existed = ConsulScriptedAnswer.RolledBack(0);
        var stored = Stored(LiveDeadline, RecordIndex);
        var handler = new ConsulScriptedHandler(existed, stored);
        var service = CreateService(handler);

        var result = await service.CreateAsync(
            Key,
            Value,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(RecordWriteResult.Conflict, result);
    }

    [Fact]
    public async Task CreateAsync_LiveKeyPresent_ReadsItConsistently()
    {
        var existed = ConsulScriptedAnswer.RolledBack(0);
        var stored = Stored(LiveDeadline, RecordIndex);
        var handler = new ConsulScriptedHandler(existed, stored);
        var service = CreateService(handler);

        await service.CreateAsync(
            Key,
            Value,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(ReadRoute, handler.Requests[1].Target);
    }

    [Fact]
    public async Task CreateAsync_KeyPastItsDeadline_ReturnsTheIndexOfTheWriteAsItsRevision()
    {
        var existed = ConsulScriptedAnswer.RolledBack(0);
        var stored = Stored(PastDeadline, RecordIndex);
        var written = Written();
        var handler = new ConsulScriptedHandler(existed, stored, written);
        var service = CreateService(handler);

        var result = await service.CreateAsync(
            Key,
            Value,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.True(result.IsWritten);
        Assert.Equal(WrittenRevision, result.Revision);
    }

    [Fact]
    public async Task CreateAsync_KeyPastItsDeadline_ReplacesItWithADeleteCasOfItsIndex()
    {
        var existed = ConsulScriptedAnswer.RolledBack(0);
        var stored = Stored(PastDeadline, RecordIndex);
        var written = Written();
        var handler = new ConsulScriptedHandler(existed, stored, written);
        var service = CreateService(handler);

        await service.CreateAsync(
            Key,
            Value,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        var operations = OperationsOf(handler.Requests[2]);
        Assert.Equal(ConsulTxnKv.Verbs.DeleteCas, operations[0].Verb);
        Assert.Equal(RecordIndex, operations[0].Index);
    }

    [Fact]
    public async Task CreateAsync_KeyRewrittenBeforeTheReplace_ReturnsConflict()
    {
        var existed = ConsulScriptedAnswer.RolledBack(0);
        var past = Stored(PastDeadline, RecordIndex);
        var changed = ConsulScriptedAnswer.RolledBack(0);
        var existedAgain = ConsulScriptedAnswer.RolledBack(0);
        var live = Stored(LiveDeadline, RecordIndex);
        var handler = new ConsulScriptedHandler(existed, past, changed, existedAgain, live);
        var service = CreateService(handler);

        var result = await service.CreateAsync(
            Key,
            Value,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(RecordWriteResult.Conflict, result);
    }

    [Fact]
    public async Task CreateAsync_KeyGoneBeforeTheRead_WritesItOnTheNextAttempt()
    {
        var existed = ConsulScriptedAnswer.RolledBack(0);
        var gone = ConsulScriptedAnswer.NotFound;
        var written = Written();
        var handler = new ConsulScriptedHandler(existed, gone, written);
        var service = CreateService(handler);

        var result = await service.CreateAsync(
            Key,
            Value,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.True(result.IsWritten);
        Assert.Equal(WrittenRevision, result.Revision);
    }

    [Fact]
    public async Task CreateAsync_AppliedWithoutAnIndex_ThrowsUnavailableOutcomeUnknown()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .CreateAsync(Key, Value, Expiring, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
    }

    #endregion

    #region ReadAsync Tests

    [Fact]
    public async Task ReadAsync_NullKey_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.ReadAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public async Task ReadAsync_AbsentKey_ReturnsNull()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        var record = await service.ReadAsync(Key, null, TestContext.Current.CancellationToken);

        Assert.Null(record);
    }

    [Fact]
    public async Task ReadAsync_KeyPastItsDeadline_ReturnsNull()
    {
        var stored = Stored(PastDeadline, RecordIndex);
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);

        var record = await service.ReadAsync(Key, null, TestContext.Current.CancellationToken);

        Assert.Null(record);
    }

    [Fact]
    public async Task ReadAsync_LiveKey_ReturnsItsModifyIndexAsItsRevision()
    {
        var stored = Stored(LiveDeadline, RecordIndex);
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);

        var record = await service.ReadAsync(Key, null, TestContext.Current.CancellationToken);

        Assert.NotNull(record);
        Assert.Equal(Expected, record.Revision);
    }

    [Fact]
    public async Task ReadAsync_PersistentKey_ReturnsItsValue()
    {
        var stored = Stored(NoDeadline, RecordIndex);
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);

        var record = await service.ReadAsync(Key, null, TestContext.Current.CancellationToken);

        Assert.NotNull(record);
        var value = record.Value.ToArray();
        Assert.Equal(Value, value);
    }

    [Fact]
    public async Task ReadAsync_Key_ReadsItConsistently()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        await service.ReadAsync(Key, null, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(ReadRoute, request.Target);
    }

    #endregion

    #region CompareAndSwapAsync Tests

    [Fact]
    public async Task CompareAndSwapAsync_NullKey_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .CompareAndSwapAsync(
                    null!,
                    Expected,
                    Value,
                    Expiring,
                    null,
                    TestContext.Current.CancellationToken
                )
                .AsTask()
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public async Task CompareAndSwapAsync_NullExpected_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .CompareAndSwapAsync(
                    Key,
                    null!,
                    Value,
                    Expiring,
                    null,
                    TestContext.Current.CancellationToken
                )
                .AsTask()
        );

        Assert.Equal("expected", exception.ParamName);
    }

    [Fact]
    public async Task CompareAndSwapAsync_NullLifetime_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .CompareAndSwapAsync(
                    Key,
                    Expected,
                    Value,
                    null!,
                    null,
                    TestContext.Current.CancellationToken
                )
                .AsTask()
        );

        Assert.Equal("lifetime", exception.ParamName);
    }

    [Fact]
    public async Task CompareAndSwapAsync_ValueTooLong_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service
                .CompareAndSwapAsync(
                    Key,
                    Expected,
                    TooLong,
                    Expiring,
                    null,
                    TestContext.Current.CancellationToken
                )
                .AsTask()
        );

        Assert.Equal("value", exception.ParamName);
    }

    [Fact]
    public async Task CompareAndSwapAsync_ValueTooLong_ThrowsTheValueTooLongMessage()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service
                .CompareAndSwapAsync(
                    Key,
                    Expected,
                    TooLong,
                    Expiring,
                    null,
                    TestContext.Current.CancellationToken
                )
                .AsTask()
        );

        Assert.StartsWith(ValueTooLongMessage, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CompareAndSwapAsync_LifetimeOfASessionTheProviderNeverIssued_ReturnsSessionEndedWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var result = await service.CompareAndSwapAsync(
            Key,
            Expected,
            Value,
            ForeignBound,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(RecordWriteResult.SessionEnded, result);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task CompareAndSwapAsync_Key_ReadsItConsistently()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        await service.CompareAndSwapAsync(
            Key,
            Expected,
            Value,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        var request = Assert.Single(handler.Requests);
        Assert.Equal(ReadRoute, request.Target);
    }

    [Fact]
    public async Task CompareAndSwapAsync_AbsentKey_ReturnsNotFound()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        var result = await service.CompareAndSwapAsync(
            Key,
            Expected,
            Value,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(RecordWriteResult.NotFound, result);
    }

    [Fact]
    public async Task CompareAndSwapAsync_KeyPastItsDeadline_ReturnsNotFound()
    {
        var stored = Stored(PastDeadline, RecordIndex);
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);

        var result = await service.CompareAndSwapAsync(
            Key,
            Expected,
            Value,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(RecordWriteResult.NotFound, result);
    }

    [Fact]
    public async Task CompareAndSwapAsync_KeyAtAnotherRevision_ReturnsConflict()
    {
        var stored = Stored(LiveDeadline, ChangedIndex);
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);

        var result = await service.CompareAndSwapAsync(
            Key,
            Expected,
            Value,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(RecordWriteResult.Conflict, result);
    }

    [Fact]
    public async Task CompareAndSwapAsync_KeyAtTheExpectedRevision_ReturnsTheIndexOfTheWriteAsItsRevision()
    {
        var stored = Stored(LiveDeadline, RecordIndex);
        var written = Written();
        var handler = new ConsulScriptedHandler(stored, written);
        var service = CreateService(handler);

        var result = await service.CompareAndSwapAsync(
            Key,
            Expected,
            Value,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.True(result.IsWritten);
        Assert.Equal(WrittenRevision, result.Revision);
    }

    [Fact]
    public async Task CompareAndSwapAsync_KeyAtTheExpectedRevision_ChecksItsIndexBeforeTheWrite()
    {
        var stored = Stored(LiveDeadline, RecordIndex);
        var written = Written();
        var handler = new ConsulScriptedHandler(stored, written);
        var service = CreateService(handler);

        await service.CompareAndSwapAsync(
            Key,
            Expected,
            Value,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        var operations = OperationsOf(handler.Requests[1]);
        Assert.Equal(ConsulTxnKv.Verbs.CheckIndex, operations[0].Verb);
        Assert.Equal(RecordIndex, operations[0].Index);
    }

    [Fact]
    public async Task CompareAndSwapAsync_TimeToLive_WritesTheDeadlineInTheFlags()
    {
        var stored = Stored(LiveDeadline, RecordIndex);
        var written = Written();
        var handler = new ConsulScriptedHandler(stored, written);
        var service = CreateService(handler);

        await service.CompareAndSwapAsync(
            Key,
            Expected,
            Value,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        var operations = OperationsOf(handler.Requests[1]);
        Assert.Equal(WrittenDeadline, operations[1].Flags);
    }

    [Fact]
    public async Task CompareAndSwapAsync_Persistent_WritesNoDeadline()
    {
        var stored = Stored(LiveDeadline, RecordIndex);
        var written = Written();
        var handler = new ConsulScriptedHandler(stored, written);
        var service = CreateService(handler);

        await service.CompareAndSwapAsync(
            Key,
            Expected,
            Value,
            RecordLifetime.Persistent,
            null,
            TestContext.Current.CancellationToken
        );

        var operations = OperationsOf(handler.Requests[1]);
        Assert.Equal(NoDeadline, operations[1].Flags);
    }

    [Fact]
    public async Task CompareAndSwapAsync_KeyChangedBeforeTheWrite_ReturnsConflict()
    {
        var stored = Stored(LiveDeadline, RecordIndex);
        var changed = ConsulScriptedAnswer.RolledBack(0);
        var storedAgain = Stored(LiveDeadline, ChangedIndex);
        var handler = new ConsulScriptedHandler(stored, changed, storedAgain);
        var service = CreateService(handler);

        var result = await service.CompareAndSwapAsync(
            Key,
            Expected,
            Value,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(RecordWriteResult.Conflict, result);
    }

    [Fact]
    public async Task CompareAndSwapAsync_SessionEnded_ReturnsSessionEnded()
    {
        var stored = Stored(LiveDeadline, RecordIndex);
        var ended = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(stored, ended);
        var service = CreateService(handler);

        var result = await service.CompareAndSwapAsync(
            Key,
            Expected,
            Value,
            Bound,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(RecordWriteResult.SessionEnded, result);
    }

    [Fact]
    public async Task CompareAndSwapAsync_LockRefused_ReturnsConflict()
    {
        var stored = Stored(LiveDeadline, RecordIndex);
        var refused = ConsulScriptedAnswer.RolledBack(2);
        var handler = new ConsulScriptedHandler(stored, refused, ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        var result = await service.CompareAndSwapAsync(
            Key,
            Expected,
            Value,
            Bound,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Same(RecordWriteResult.Conflict, result);
    }

    [Fact]
    public async Task CompareAndSwapAsync_KeyHeldByAnotherSession_ReleasesThatLockBeforeTheLockOfTheSession()
    {
        var held = StoredHeldBy(OtherSessionText);
        var written = Written();
        var handler = new ConsulScriptedHandler(held, written);
        var service = CreateService(handler);

        await service.CompareAndSwapAsync(
            Key,
            Expected,
            Value,
            Bound,
            null,
            TestContext.Current.CancellationToken
        );

        var operations = OperationsOf(handler.Requests[1]);
        Assert.Equal(4, operations.Length);
        Assert.Equal(ConsulTxnKv.Verbs.Unlock, operations[2].Verb);
        Assert.Equal(OtherSessionText, operations[2].Session);
        Assert.Equal(ConsulTxnKv.Verbs.Lock, operations[3].Verb);
        Assert.Equal(SessionText, operations[3].Session);
    }

    [Fact]
    public async Task CompareAndSwapAsync_KeyHeldByTheSameSession_LocksItAgainWithoutARelease()
    {
        var held = StoredHeldBy(SessionText);
        var written = Written();
        var handler = new ConsulScriptedHandler(held, written);
        var service = CreateService(handler);

        await service.CompareAndSwapAsync(
            Key,
            Expected,
            Value,
            Bound,
            null,
            TestContext.Current.CancellationToken
        );

        var operations = OperationsOf(handler.Requests[1]);
        Assert.Equal(3, operations.Length);
        Assert.Equal(ConsulTxnKv.Verbs.Lock, operations[2].Verb);
    }

    [Fact]
    public async Task CompareAndSwapAsync_KeyHeldByASessionWithAPersistentLifetime_ReleasesItsLockInPlaceOfTheSet()
    {
        var held = StoredHeldBy(OtherSessionText);
        var written = Written();
        var handler = new ConsulScriptedHandler(held, written);
        var service = CreateService(handler);

        await service.CompareAndSwapAsync(
            Key,
            Expected,
            Value,
            RecordLifetime.Persistent,
            null,
            TestContext.Current.CancellationToken
        );

        var operations = OperationsOf(handler.Requests[1]);
        Assert.Equal(2, operations.Length);
        Assert.Equal(ConsulTxnKv.Verbs.Unlock, operations[1].Verb);
        Assert.Equal(OtherSessionText, operations[1].Session);
    }

    [Fact]
    public async Task CompareAndSwapAsync_KeyHeldByASessionWithATimeToLive_ReleasesItsLockWithTheDeadline()
    {
        var held = StoredHeldBy(OtherSessionText);
        var written = Written();
        var handler = new ConsulScriptedHandler(held, written);
        var service = CreateService(handler);

        await service.CompareAndSwapAsync(
            Key,
            Expected,
            Value,
            Expiring,
            null,
            TestContext.Current.CancellationToken
        );

        var operations = OperationsOf(handler.Requests[1]);
        Assert.Equal(ConsulTxnKv.Verbs.Unlock, operations[1].Verb);
        Assert.Equal(WrittenDeadline, operations[1].Flags);
    }

    #endregion

    #region CompareAndDeleteAsync Tests

    [Fact]
    public async Task CompareAndDeleteAsync_NullKey_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .CompareAndDeleteAsync(null!, Expected, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public async Task CompareAndDeleteAsync_NullExpected_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .CompareAndDeleteAsync(Key, null!, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("expected", exception.ParamName);
    }

    [Fact]
    public async Task CompareAndDeleteAsync_Key_ReadsItConsistently()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        await service.CompareAndDeleteAsync(
            Key,
            Expected,
            null,
            TestContext.Current.CancellationToken
        );

        var request = Assert.Single(handler.Requests);
        Assert.Equal(ReadRoute, request.Target);
    }

    [Fact]
    public async Task CompareAndDeleteAsync_AbsentKey_ReturnsNotFound()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        var status = await service.CompareAndDeleteAsync(
            Key,
            Expected,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(RecordDeleteStatus.NotFound, status);
    }

    [Fact]
    public async Task CompareAndDeleteAsync_KeyPastItsDeadline_ReturnsNotFound()
    {
        var stored = Stored(PastDeadline, RecordIndex);
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);

        var status = await service.CompareAndDeleteAsync(
            Key,
            Expected,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(RecordDeleteStatus.NotFound, status);
    }

    [Fact]
    public async Task CompareAndDeleteAsync_KeyAtAnotherRevision_ReturnsConflict()
    {
        var stored = Stored(LiveDeadline, ChangedIndex);
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);

        var status = await service.CompareAndDeleteAsync(
            Key,
            Expected,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(RecordDeleteStatus.Conflict, status);
    }

    [Fact]
    public async Task CompareAndDeleteAsync_KeyAtTheExpectedRevision_ReturnsDeleted()
    {
        var stored = Stored(LiveDeadline, RecordIndex);
        var handler = new ConsulScriptedHandler(stored, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        var status = await service.CompareAndDeleteAsync(
            Key,
            Expected,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(RecordDeleteStatus.Deleted, status);
    }

    [Fact]
    public async Task CompareAndDeleteAsync_KeyAtTheExpectedRevision_ChecksItsIndexBeforeTheDelete()
    {
        var stored = Stored(LiveDeadline, RecordIndex);
        var handler = new ConsulScriptedHandler(stored, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.CompareAndDeleteAsync(
            Key,
            Expected,
            null,
            TestContext.Current.CancellationToken
        );

        var operations = OperationsOf(handler.Requests[1]);
        Assert.Equal(ConsulTxnKv.Verbs.CheckIndex, operations[0].Verb);
        Assert.Equal(RecordIndex, operations[0].Index);
    }

    [Fact]
    public async Task CompareAndDeleteAsync_KeyAtTheExpectedRevision_DeletesItAfterTheCheck()
    {
        var stored = Stored(LiveDeadline, RecordIndex);
        var handler = new ConsulScriptedHandler(stored, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.CompareAndDeleteAsync(
            Key,
            Expected,
            null,
            TestContext.Current.CancellationToken
        );

        var operations = OperationsOf(handler.Requests[1]);
        Assert.Equal(ConsulTxnKv.Verbs.Delete, operations[1].Verb);
        Assert.Equal(RecordPath, operations[1].Key);
    }

    [Fact]
    public async Task CompareAndDeleteAsync_KeyChangedBeforeTheDelete_ReturnsConflict()
    {
        var stored = Stored(LiveDeadline, RecordIndex);
        var changed = ConsulScriptedAnswer.RolledBack(0);
        var storedAgain = Stored(LiveDeadline, ChangedIndex);
        var handler = new ConsulScriptedHandler(stored, changed, storedAgain);
        var service = CreateService(handler);

        var status = await service.CompareAndDeleteAsync(
            Key,
            Expected,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(RecordDeleteStatus.Conflict, status);
    }

    #endregion

    #region TakeAsync Tests

    [Fact]
    public async Task TakeAsync_NullKey_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.TakeAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public async Task TakeAsync_Key_ReadsItConsistently()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        await service.TakeAsync(Key, null, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(ReadRoute, request.Target);
    }

    [Fact]
    public async Task TakeAsync_AbsentKey_ReturnsNull()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        var record = await service.TakeAsync(Key, null, TestContext.Current.CancellationToken);

        Assert.Null(record);
    }

    [Fact]
    public async Task TakeAsync_KeyPastItsDeadline_ReturnsNull()
    {
        var stored = Stored(PastDeadline, RecordIndex);
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);

        var record = await service.TakeAsync(Key, null, TestContext.Current.CancellationToken);

        Assert.Null(record);
    }

    [Fact]
    public async Task TakeAsync_LiveKey_ReturnsItsModifyIndexAsItsRevision()
    {
        var stored = Stored(LiveDeadline, RecordIndex);
        var handler = new ConsulScriptedHandler(stored, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        var record = await service.TakeAsync(Key, null, TestContext.Current.CancellationToken);

        Assert.NotNull(record);
        Assert.Equal(Expected, record.Revision);
    }

    [Fact]
    public async Task TakeAsync_LiveKey_ChecksItsIndexBeforeTheDelete()
    {
        var stored = Stored(LiveDeadline, RecordIndex);
        var handler = new ConsulScriptedHandler(stored, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.TakeAsync(Key, null, TestContext.Current.CancellationToken);

        var operations = OperationsOf(handler.Requests[1]);
        Assert.Equal(ConsulTxnKv.Verbs.CheckIndex, operations[0].Verb);
        Assert.Equal(RecordIndex, operations[0].Index);
    }

    [Fact]
    public async Task TakeAsync_LiveKey_DeletesItAfterTheCheck()
    {
        var stored = Stored(LiveDeadline, RecordIndex);
        var handler = new ConsulScriptedHandler(stored, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.TakeAsync(Key, null, TestContext.Current.CancellationToken);

        var operations = OperationsOf(handler.Requests[1]);
        Assert.Equal(ConsulTxnKv.Verbs.Delete, operations[1].Verb);
        Assert.Equal(RecordPath, operations[1].Key);
    }

    [Fact]
    public async Task TakeAsync_KeyDeletedBeforeTheDelete_ReturnsNull()
    {
        var stored = Stored(LiveDeadline, RecordIndex);
        var changed = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(stored, changed, ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        var record = await service.TakeAsync(Key, null, TestContext.Current.CancellationToken);

        Assert.Null(record);
    }

    [Fact]
    public async Task TakeAsync_KeyChangedBeforeTheDelete_TakesItAtItsNewRevision()
    {
        var stored = Stored(LiveDeadline, RecordIndex);
        var changed = ConsulScriptedAnswer.RolledBack(0);
        var storedAgain = Stored(LiveDeadline, ChangedIndex);
        var applied = ConsulScriptedAnswer.Applied;
        var handler = new ConsulScriptedHandler(stored, changed, storedAgain, applied);
        var service = CreateService(handler);

        var record = await service.TakeAsync(Key, null, TestContext.Current.CancellationToken);

        Assert.NotNull(record);
        Assert.Equal(ChangedRevision, record.Revision);
    }

    [Fact]
    public async Task TakeAsync_ValueTheProviderDidNotWrite_ThrowsUnavailableNotAppliedWithTheUnreadableMessage()
    {
        var foreign = Foreign();
        var handler = new ConsulScriptedHandler(foreign);
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service.TakeAsync(Key, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(UnreadableMessage, exception.Message);
    }

    [Fact]
    public async Task TakeAsync_ValueTheProviderDidNotWrite_SendsNoDelete()
    {
        var foreign = Foreign();
        var handler = new ConsulScriptedHandler(foreign);
        var service = CreateService(handler);

        await Assert.ThrowsAsync<CoordinationException>(() =>
            service.TakeAsync(Key, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Single(handler.Requests);
    }

    #endregion

    #region ListAsync Tests

    [Fact]
    public async Task ListAsync_NullPrefix_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .ListAsync(null!, FirstPage, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("prefix", exception.ParamName);
    }

    [Fact]
    public async Task ListAsync_NullPage_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.ListAsync(Key, null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("page", exception.ParamName);
    }

    [Fact]
    public async Task ListAsync_TokenNoListingGave_ThrowsForThePage()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service
                .ListAsync(Key, ForeignPage, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("page", exception.ParamName);
    }

    [Fact]
    public async Task ListAsync_TokenNoListingGave_ThrowsTheForeignTokenMessage()
    {
        const string expected =
            "The continuation token was not issued by the Consul provider's listing of records.";
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service
                .ListAsync(Key, ForeignPage, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.StartsWith(expected, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ListAsync_Prefix_ReadsItsPathRecursivelyAndConsistently()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        await service.ListAsync(Key, FirstPage, null, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(ListRoute, request.Target);
    }

    [Fact]
    public async Task ListAsync_PrefixWithAPartitionDepth_ReadsThePathOfDepthZero()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);
        var partitioned = Key with { PartitionDepth = 1 };

        await service.ListAsync(
            partitioned,
            FirstPage,
            null,
            TestContext.Current.CancellationToken
        );

        var request = Assert.Single(handler.Requests);
        Assert.Equal(ListRoute, request.Target);
    }

    [Fact]
    public async Task ListAsync_LiveRecordUnderThePrefix_ListsIt()
    {
        var stored = Stored(LiveDeadline, RecordIndex);
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);

        var page = await service.ListAsync(
            Key,
            FirstPage,
            null,
            TestContext.Current.CancellationToken
        );

        var record = Assert.Single(page.Records);
        Assert.Equal(Key, record.Key);
    }

    [Fact]
    public async Task ListAsync_PageWithALimit_ListsNoMoreRecordsThanTheLimit()
    {
        var first = EntryOf(FirstKey, LiveDeadline, RecordIndex);
        var second = EntryOf(SecondKey, LiveDeadline, RecordIndex);
        var stored = ConsulScriptedAnswer.Stored(first, second);
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);

        var page = await service.ListAsync(
            Key,
            SingleRecordPage,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Single(page.Records);
    }

    [Fact]
    public async Task ListAsync_TokenOfThePageBefore_ListsTheOtherRecord()
    {
        var first = EntryOf(FirstKey, LiveDeadline, RecordIndex);
        var second = EntryOf(SecondKey, LiveDeadline, RecordIndex);
        var stored = ConsulScriptedAnswer.Stored(first, second);
        var handler = new ConsulScriptedHandler(stored, stored);
        var service = CreateService(handler);
        var before = await service.ListAsync(
            Key,
            SingleRecordPage,
            null,
            TestContext.Current.CancellationToken
        );
        var following = new RecordPageRequest(1) { ContinuationToken = before.ContinuationToken };

        var after = await service.ListAsync(
            Key,
            following,
            null,
            TestContext.Current.CancellationToken
        );

        var listedBefore = Assert.Single(before.Records);
        var listedAfter = Assert.Single(after.Records);
        Assert.NotEqual(listedBefore.Key, listedAfter.Key);
    }

    [Fact]
    public async Task ListAsync_RecordPastItsDeadline_LeavesItOut()
    {
        var live = EntryOf(FirstKey, LiveDeadline, RecordIndex);
        var expired = EntryOf(SecondKey, PastDeadline, RecordIndex);
        var stored = ConsulScriptedAnswer.Stored(live, expired);
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);

        var page = await service.ListAsync(
            Key,
            FirstPage,
            null,
            TestContext.Current.CancellationToken
        );

        var only = Assert.Single(page.Records);
        Assert.Equal(FirstKey, only.Key);
    }

    #endregion
}
