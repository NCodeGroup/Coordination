// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Tests;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Records.Tests;

public sealed class ConsulRecordWatchServiceTests : IDisposable
{
    private const string RecordPath = "ncode-coordination/prod/ttcell/_r/ta/";

    private const string ReadRoute = "/v1/kv/ncode-coordination/prod/ttcell/_r/ta/?consistent";

    private const string PrefixRoute =
        "/v1/kv/ncode-coordination/prod/ttcell/_r/tcfg/?recurse&consistent";

    private const ulong LowerIndex = 5;

    private const ulong StoredIndex = 7;

    private const ulong NextIndex = 9;

    private const ulong NoDeadline = 0;

    private const ulong Deadline = 1_767_225_602_000;

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static CoordinationKey Key { get; } = Keyspace.CreateKey("a");

    private static CoordinationKey Prefix { get; } = Keyspace.CreateKey("cfg");

    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static TimeSpan PastTheDeadline { get; } = TimeSpan.FromSeconds(2);

    private static byte[] Data { get; } = [1, 2];

    private static Revision StoredRevision { get; } = new((long)StoredIndex);

    private static Revision NextRevision { get; } = new((long)NextIndex);

    private static Revision LowerRevision { get; } = new((long)LowerIndex);

    private static OperationOptions WithExtension { get; } =
        new()
        {
            Extensions = ImmutableDictionary<string, string>.Empty.Add("consul.unknown", "on"),
        };

    private ConsulTestScope Scope { get; } = new();

    private FakeTimeProvider Time { get; } = new(Start);

    public void Dispose() => Scope.Dispose();

    private static ConsulScriptedAnswer RecordAt(ulong index, ulong deadline)
    {
        var value = ConsulStates.WriteRecord(Key, Data);
        var entry = new ConsulKvEntry
        {
            Key = RecordPath,
            Value = value,
            Flags = deadline,
            ModifyIndex = index,
        };

        return ConsulScriptedAnswer.Stored(entry) with
        {
            Index = index,
        };
    }

    private static ConsulScriptedAnswer AbsentAt(ulong index) =>
        ConsulScriptedAnswer.NotFound with
        {
            Index = index,
        };

    private ConsulRecordWatchService CreateService(ConsulScriptedHandler handler)
    {
        var store = ConsulScriptedServers.CreateStore(Scope, handler, Time);
        var watches = ConsulScriptedServers.CreateWatches(store);

        return new ConsulRecordWatchService(store, watches);
    }

    private IAsyncEnumerator<RecordChange> WatchKey(ConsulScriptedHandler handler)
    {
        var service = CreateService(handler);

        return service
            .WatchKeyAsync(Key, null, null, TestContext.Current.CancellationToken)
            .GetAsyncEnumerator(TestContext.Current.CancellationToken);
    }

    private async ValueTask<RecordChange> WrittenChangeAsync(CancellationToken cancellationToken)
    {
        var absent = AbsentAt(LowerIndex);
        var written = RecordAt(NextIndex, NoDeadline);
        var handler = new ConsulScriptedHandler(absent, written);
        await using var stream = WatchKey(handler);
        await ConsulStreams.NextAsync(stream, cancellationToken);

        return await ConsulStreams.NextAsync(stream, cancellationToken);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullStore_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = ConsulScriptedServers.CreateStore(Scope, handler, Time);
        var watches = ConsulScriptedServers.CreateWatches(store);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulRecordWatchService(null!, watches)
        );

        Assert.Equal("store", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullWatches_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = ConsulScriptedServers.CreateStore(Scope, handler, Time);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulRecordWatchService(store, null!)
        );

        Assert.Equal("watches", exception.ParamName);
    }

    #endregion

    #region WatchKeyAsync Tests

    [Fact]
    public void WatchKeyAsync_NullKey_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            service.WatchKeyAsync(null!, null, null, TestContext.Current.CancellationToken)
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public void WatchKeyAsync_OptionsWithAnExtension_ThrowsUnsupportedWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = Assert.Throws<CoordinationException>(() =>
            service.WatchKeyAsync(Key, null, WithExtension, TestContext.Current.CancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task WatchKeyAsync_Started_ReadsTheKeyConsistently()
    {
        var stored = RecordAt(StoredIndex, NoDeadline);
        var handler = new ConsulScriptedHandler(stored);
        await using var stream = WatchKey(handler);

        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(ReadRoute, request.Target);
    }

    [Fact]
    public async Task WatchKeyAsync_StartedAfterARevision_YieldsAResyncAtTheReadsRevision()
    {
        var stored = RecordAt(StoredIndex, NoDeadline);
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);
        await using var stream = service
            .WatchKeyAsync(Key, LowerRevision, null, TestContext.Current.CancellationToken)
            .GetAsyncEnumerator(TestContext.Current.CancellationToken);

        var first = await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        Assert.True(first.IsResync);
        Assert.Equal(StoredRevision, first.Revision);
    }

    [Fact]
    public async Task WatchKeyAsync_RecordWritten_YieldsAWrittenChange()
    {
        var change = await WrittenChangeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(RecordChangeKind.Written, change.Kind);
    }

    [Fact]
    public async Task WatchKeyAsync_RecordWritten_YieldsAChangeOfTheKey()
    {
        var change = await WrittenChangeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(Key, change.Key);
    }

    [Fact]
    public async Task WatchKeyAsync_RecordWritten_YieldsTheWriteAtItsRevision()
    {
        var change = await WrittenChangeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(NextRevision, change.Revision);
    }

    [Fact]
    public async Task WatchKeyAsync_RecordWritten_YieldsTheRecordsValue()
    {
        var change = await WrittenChangeAsync(TestContext.Current.CancellationToken);

        var value = change.Record?.Value.ToArray();
        Assert.Equal(Data, value);
    }

    [Fact]
    public async Task WatchKeyAsync_RecordDeleted_YieldsTheDeletionAtTheAnswersRevision()
    {
        var stored = RecordAt(StoredIndex, NoDeadline);
        var absent = AbsentAt(NextIndex);
        var handler = new ConsulScriptedHandler(stored, absent);
        await using var stream = WatchKey(handler);
        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        var change = await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        Assert.Equal(RecordChangeKind.Deleted, change.Kind);
        Assert.Equal(Key, change.Key);
        Assert.Equal(NextRevision, change.Revision);
    }

    [Fact]
    public async Task WatchKeyAsync_RecordPastItsDeadline_YieldsItsDeletion()
    {
        var stored = RecordAt(StoredIndex, Deadline);
        var handler = new ConsulScriptedHandler(stored, ConsulScriptedAnswer.Unanswered);
        await using var stream = WatchKey(handler);
        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);
        var next = ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken).AsTask();
        await handler.Holding;

        Time.Advance(PastTheDeadline);
        var change = await next;

        Assert.Equal(RecordChangeKind.Deleted, change.Kind);
        Assert.Equal(Key, change.Key);
        Assert.Equal(StoredRevision, change.Revision);
    }

    [Fact]
    public async Task WatchKeyAsync_TokenCanceledWhileTheNextReadWaits_EndsWithACancellation()
    {
        var stored = RecordAt(StoredIndex, NoDeadline);
        var handler = new ConsulScriptedHandler(stored, ConsulScriptedAnswer.Unanswered);
        var service = CreateService(handler);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        await using var stream = service
            .WatchKeyAsync(Key, null, null, source.Token)
            .GetAsyncEnumerator(source.Token);
        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);
        var next = ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken).AsTask();
        await handler.Holding;

        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next);
    }

    [Fact]
    public async Task WatchKeyAsync_IndexGoesBackwards_YieldsAResyncAtTheAnswersRevision()
    {
        var stored = RecordAt(StoredIndex, NoDeadline);
        var reset = RecordAt(LowerIndex, NoDeadline);
        var handler = new ConsulScriptedHandler(stored, reset);
        await using var stream = WatchKey(handler);
        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        var change = await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        Assert.True(change.IsResync);
        Assert.Equal(LowerRevision, change.Revision);
    }

    #endregion

    #region WatchPrefixAsync Tests

    [Fact]
    public void WatchPrefixAsync_NullPrefix_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            service.WatchPrefixAsync(null!, null, null, TestContext.Current.CancellationToken)
        );

        Assert.Equal("prefix", exception.ParamName);
    }

    [Fact]
    public void WatchPrefixAsync_OptionsWithAnExtension_ThrowsUnsupportedWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = Assert.Throws<CoordinationException>(() =>
            service.WatchPrefixAsync(
                Prefix,
                null,
                WithExtension,
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task WatchPrefixAsync_Started_ReadsThePrefixRecursivelyAndConsistently()
    {
        var absent = AbsentAt(StoredIndex);
        var handler = new ConsulScriptedHandler(absent);
        var service = CreateService(handler);
        await using var stream = service
            .WatchPrefixAsync(Prefix, null, null, TestContext.Current.CancellationToken)
            .GetAsyncEnumerator(TestContext.Current.CancellationToken);

        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(PrefixRoute, request.Target);
    }

    [Fact]
    public async Task WatchPrefixAsync_PartitionedPrefix_ReadsThePathOfThePrefixAtDepthZero()
    {
        var absent = AbsentAt(StoredIndex);
        var handler = new ConsulScriptedHandler(absent);
        var service = CreateService(handler);
        var partitioned = Prefix with { PartitionDepth = 1 };
        await using var stream = service
            .WatchPrefixAsync(partitioned, null, null, TestContext.Current.CancellationToken)
            .GetAsyncEnumerator(TestContext.Current.CancellationToken);

        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(PrefixRoute, request.Target);
    }

    [Fact]
    public async Task WatchPrefixAsync_Started_YieldsAResyncAtTheReadsRevision()
    {
        var absent = AbsentAt(StoredIndex);
        var handler = new ConsulScriptedHandler(absent);
        var service = CreateService(handler);
        await using var stream = service
            .WatchPrefixAsync(Prefix, null, null, TestContext.Current.CancellationToken)
            .GetAsyncEnumerator(TestContext.Current.CancellationToken);

        var first = await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        Assert.True(first.IsResync);
        Assert.Equal(StoredRevision, first.Revision);
    }

    #endregion
}
