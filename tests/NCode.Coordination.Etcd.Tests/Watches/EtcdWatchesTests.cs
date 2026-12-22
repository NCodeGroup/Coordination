// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.IO.Pipelines;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Records;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Watches.Tests;

public sealed class EtcdWatchesTests(EtcdServers servers) : IDisposable
{
    private const string Created =
        "{\"result\":{\"header\":{\"revision\":\"4\"},\"created\":true}}";

    private const string Compacted =
        "{\"result\":{\"header\":{\"revision\":\"9\"},\"canceled\":true,\"compact_revision\":\"9\"}}";

    private const string Ended =
        "{\"result\":{\"header\":{},\"canceled\":true,\"cancel_reason\":\"permission denied\"}}";

    private static TimeSpan WaitLimit { get; } = TimeSpan.FromSeconds(10);

    private static string Changed(params long[] revisions)
    {
        var line = new StringBuilder("{\"result\":{\"header\":{},\"events\":[");
        for (var index = 0; index < revisions.Length; index++)
        {
            if (index > 0)
            {
                line.Append(',');
            }

            line.Append("{\"kv\":{\"key\":\"ay8=\",\"mod_revision\":\"")
                .Append(revisions[index])
                .Append("\"}}");
        }

        return line.Append("]}}").ToString();
    }

    private static async ValueTask WriteLinesAsync(
        PipeWriter body,
        CancellationToken cancellationToken,
        params string[] lines
    )
    {
        foreach (var line in lines)
        {
            var bytes = Encoding.UTF8.GetBytes(line + "\n");
            await body.WriteAsync(bytes, cancellationToken);
        }
    }

    private static async ValueTask WriteChangeAsync(
        PipeWriter body,
        CancellationToken cancellationToken,
        params long[] revisions
    )
    {
        var line = Changed(revisions);
        await WriteLinesAsync(body, cancellationToken, line);
    }

    private static int CountWatches(EtcdQueuedHandler handler)
    {
        var count = 0;
        foreach (var uri in handler.Uris)
        {
            if (uri?.AbsolutePath == "/v3/watch")
            {
                count++;
            }
        }

        return count;
    }

    private static async ValueTask WaitForWatchesAsync(
        EtcdQueuedHandler handler,
        int count,
        CancellationToken cancellationToken
    )
    {
        var elapsed = Stopwatch.StartNew();
        while (CountWatches(handler) < count)
        {
            Assert.True(elapsed.Elapsed < WaitLimit, $"The watches did not open {count} streams.");
            await Task.Delay(10, cancellationToken);
        }
    }

    private static long[] RevisionsOf(EtcdWatchBatch batch)
    {
        var revisions = new long[batch.Events.Length];
        for (var index = 0; index < revisions.Length; index++)
        {
            revisions[index] = batch.Events[index].Kv?.ModRevision ?? 0;
        }

        return revisions;
    }

    private static async ValueTask AssertNextAsync(
        IAsyncEnumerator<EtcdWatchBatch> watch,
        params long[] expected
    )
    {
        var moved = await watch.MoveNextAsync();
        Assert.True(moved);
        var revisions = RevisionsOf(watch.Current);
        Assert.Equal(expected, revisions);
    }

    private static async ValueTask CancelAsync(
        CancellationTokenSource cancellation,
        IAsyncEnumerator<EtcdWatchBatch> watch,
        ValueTask<bool> moving
    )
    {
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await moving);
        await watch.DisposeAsync();
    }

    private static byte[] Key { get; } = "k/"u8.ToArray();

    private static EtcdWatchRange Range { get; } = new(Key, null);

    private static ValueTask<long?> ReadNothingAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<long?>(null);

    private EtcdServiceSetup<EtcdWatches> Setup { get; } =
        new(servers, (server, _, _) => EtcdTestScope.CreateWatches(server));

    private EtcdTestScope Scope { get; } = new();

    public void Dispose()
    {
        Scope.Dispose();
        Setup.Dispose();
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullServer_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdWatches(null!, TimeProvider.System, NullLogger<EtcdWatches>.Instance)
        );

        Assert.Equal("server", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullTime_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdWatches(server, null!, NullLogger<EtcdWatches>.Instance)
        );

        Assert.Equal("time", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullLogger_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdWatches(server, TimeProvider.System, null!)
        );

        Assert.Equal("logger", exception.ParamName);
    }

    #endregion

    #region WatchAsync Tests

    [Fact]
    public void WatchAsync_NullRange_Throws()
    {
        var (_, watches) = Setup.CreateUnreached();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            watches.WatchAsync(null!, 1, TestContext.Current.CancellationToken)
        );

        Assert.Equal("range", exception.ParamName);
    }

    [Fact]
    public void WatchAsync_StartBelowOne_Throws()
    {
        var (_, watches) = Setup.CreateUnreached();

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            watches.WatchAsync(Range, 0, TestContext.Current.CancellationToken)
        );

        Assert.Equal("start", exception.ParamName);
    }

    [Fact]
    public async Task WatchAsync_ACompactedRevision_EndsAfterResync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var server = EtcdScriptedServers.Create(
            Scope,
            "{\"result\":{\"created\":true}}\n{\"result\":{\"canceled\":true,\"compact_revision\":\"3\"}}\n"
        );
        var watches = EtcdTestScope.CreateWatches(server);
        var batches = new List<EtcdWatchBatch>();

        await foreach (var batch in watches.WatchAsync(Range, 1, cancellationToken))
        {
            batches.Add(batch);
        }

        var only = Assert.Single(batches);
        Assert.True(only.IsResync);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task WatchAsync_FromAPastRevision_ReplaysEachChangeOfTheRange(string release)
    {
        var (server, watches) = Setup.Create(release);
        var cancellationToken = TestContext.Current.CancellationToken;
        var prefix = EtcdTestScope.NewKey("watches");
        byte[] first = [.. prefix, (byte)'a'];
        byte[] second = [.. prefix, (byte)'b'];
        var end = EtcdKeys.RangeEnd(prefix);
        var putFirst = new EtcdPutRequest { Key = first, Value = [1] };
        var putSecond = new EtcdPutRequest { Key = second, Value = [2] };
        var deleteFirst = new EtcdDeleteRangeRequest { Key = first };
        var written = await server.PutAsync(putFirst, cancellationToken);
        await server.PutAsync(putSecond, cancellationToken);
        await server.DeleteRangeAsync(deleteFirst, cancellationToken);
        var start = written.Header?.Revision ?? 0;
        var range = new EtcdWatchRange(prefix, end);

        var changes = new List<EtcdWatchEvent>();
        await using var stream = watches
            .WatchAsync(range, start, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);
        while (changes.Count < 3 && await stream.MoveNextAsync())
        {
            changes.AddRange(stream.Current.Events);
        }

        Assert.Collection(
            changes,
            change => Assert.Equal(first, change.Kv?.Key),
            change => Assert.Equal(second, change.Kv?.Key),
            change =>
            {
                Assert.True(change.IsDelete);
                Assert.Equal(first, change.PrevKv?.Key);
            }
        );
    }

    [Fact]
    public async Task WatchAsync_TwoWatchesOfARangeFromOneRevision_ShareOneStream()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var handler = new EtcdQueuedHandler();
        var body = handler.AnswerWritable();
        var server = EtcdScriptedServers.Create(Scope, handler);
        var watches = EtcdTestScope.CreateWatches(server);
        var first = watches.WatchAsync(Range, 5, cancellationToken);
        var second = watches.WatchAsync(Range, 5, cancellationToken);
        await using var firstWatch = first.GetAsyncEnumerator(cancellationToken);
        await using var secondWatch = second.GetAsyncEnumerator(cancellationToken);

        var firstMoving = AssertNextAsync(firstWatch, 5);
        var secondMoving = AssertNextAsync(secondWatch, 5);
        await WriteLinesAsync(body, cancellationToken, Created);
        await WriteChangeAsync(body, cancellationToken, 5);

        await firstMoving;
        await secondMoving;
        var streams = CountWatches(handler);
        Assert.Equal(1, streams);
    }

    [Fact]
    public async Task WatchAsync_WatchesFromLaterRevisions_SkipTheChangesBeforeTheirOwn()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var handler = new EtcdQueuedHandler();
        var body = handler.AnswerWritable();
        var server = EtcdScriptedServers.Create(Scope, handler);
        var watches = EtcdTestScope.CreateWatches(server);
        var fromFive = watches.WatchAsync(Range, 5, cancellationToken);
        var fromSix = watches.WatchAsync(Range, 6, cancellationToken);
        var fromSeven = watches.WatchAsync(Range, 7, cancellationToken);
        await using var fiveWatch = fromFive.GetAsyncEnumerator(cancellationToken);
        await using var sixWatch = fromSix.GetAsyncEnumerator(cancellationToken);
        await using var sevenWatch = fromSeven.GetAsyncEnumerator(cancellationToken);

        var fiveMoving = AssertNextAsync(fiveWatch, 5, 6);
        var sixMoving = AssertNextAsync(sixWatch, 6);
        var sevenMoving = AssertNextAsync(sevenWatch, 7);
        await WriteLinesAsync(body, cancellationToken, Created);
        await WriteChangeAsync(body, cancellationToken, 5, 6);
        await WriteChangeAsync(body, cancellationToken, 7);

        await fiveMoving;
        await AssertNextAsync(fiveWatch, 7);
        await sixMoving;
        await AssertNextAsync(sixWatch, 7);
        await sevenMoving;
        var streams = CountWatches(handler);
        Assert.Equal(1, streams);
    }

    [Fact]
    public async Task WatchAsync_AWatchFromARevisionTheStreamPassed_OpensAStreamOfItsOwn()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var handler = new EtcdQueuedHandler();
        var body = handler.AnswerWritable();
        handler.AnswerOpen();
        var server = EtcdScriptedServers.Create(Scope, handler);
        var watches = EtcdTestScope.CreateWatches(server);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var first = watches.WatchAsync(Range, 5, cancellationToken);
        var late = watches.WatchAsync(Range, 6, cancellation.Token);
        await using var firstWatch = first.GetAsyncEnumerator(cancellationToken);
        var lateWatch = late.GetAsyncEnumerator(cancellation.Token);

        var firstMoving = AssertNextAsync(firstWatch, 7);
        await WriteLinesAsync(body, cancellationToken, Created);
        await WriteChangeAsync(body, cancellationToken, 7);
        await firstMoving;
        var lateMoving = lateWatch.MoveNextAsync();
        await WaitForWatchesAsync(handler, 2, cancellationToken);

        Assert.Collection(
            handler.Bodies,
            text => Assert.Contains("\"start_revision\":\"5\"", text, StringComparison.Ordinal),
            text => Assert.Contains("\"start_revision\":\"6\"", text, StringComparison.Ordinal)
        );
        await CancelAsync(cancellation, lateWatch, lateMoving);
    }

    [Fact]
    public async Task WatchAsync_AfterTheLastWatchOfAStreamLeaves_OpensAnotherStream()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var handler = new EtcdQueuedHandler();
        var body = handler.AnswerWritable();
        handler.AnswerOpen();
        var server = EtcdScriptedServers.Create(Scope, handler);
        var watches = EtcdTestScope.CreateWatches(server);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var first = watches.WatchAsync(Range, 5, cancellationToken);
        var next = watches.WatchAsync(Range, 6, cancellation.Token);
        var firstWatch = first.GetAsyncEnumerator(cancellationToken);
        var nextWatch = next.GetAsyncEnumerator(cancellation.Token);

        var firstMoving = AssertNextAsync(firstWatch, 5);
        await WriteLinesAsync(body, cancellationToken, Created);
        await WriteChangeAsync(body, cancellationToken, 5);
        await firstMoving;
        await firstWatch.DisposeAsync();
        var nextMoving = nextWatch.MoveNextAsync();
        await WaitForWatchesAsync(handler, 2, cancellationToken);

        Assert.Collection(
            handler.Bodies,
            text => Assert.Contains("\"start_revision\":\"5\"", text, StringComparison.Ordinal),
            text => Assert.Contains("\"start_revision\":\"6\"", text, StringComparison.Ordinal)
        );
        await CancelAsync(cancellation, nextWatch, nextMoving);
    }

    [Fact]
    public async Task WatchAsync_AWatchThatFallsBehindItsStream_GoesOnFromItsRevisionOnAStreamOfItsOwn()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var handler = new EtcdQueuedHandler();
        var body = handler.AnswerWritable();
        handler.AnswerOpen();
        var server = EtcdScriptedServers.Create(Scope, handler);
        var watches = EtcdTestScope.CreateWatches(server);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var slow = watches.WatchAsync(Range, 5, cancellation.Token);
        var fast = watches.WatchAsync(Range, 5, cancellationToken);
        var slowWatch = slow.GetAsyncEnumerator(cancellation.Token);
        await using var fastWatch = fast.GetAsyncEnumerator(cancellationToken);
        var last = 5L + EtcdWatchSubscriber.Capacity + 1;

        var slowMoving = AssertNextAsync(slowWatch, 5);
        await WriteLinesAsync(body, cancellationToken, Created);
        for (var revision = 5L; revision <= last; revision++)
        {
            var fastMoving = AssertNextAsync(fastWatch, revision);
            await WriteChangeAsync(body, cancellationToken, revision);
            await fastMoving;
        }

        await slowMoving;
        for (var revision = 6L; revision < last; revision++)
        {
            await AssertNextAsync(slowWatch, revision);
        }

        var slowLeft = slowWatch.MoveNextAsync();
        await WaitForWatchesAsync(handler, 2, cancellationToken);

        var bodies = handler.Bodies.ToArray();
        Assert.Equal(2, bodies.Length);
        Assert.Contains($"\"start_revision\":\"{last}\"", bodies[1], StringComparison.Ordinal);
        await CancelAsync(cancellation, slowWatch, slowLeft);
    }

    [Fact]
    public async Task WatchAsync_ACompactionUnderTwoWatches_ResyncsEachAndEndsIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var handler = new EtcdQueuedHandler();
        var body = handler.AnswerWritable();
        var server = EtcdScriptedServers.Create(Scope, handler);
        var watches = EtcdTestScope.CreateWatches(server);
        var first = watches.WatchAsync(Range, 5, cancellationToken);
        var second = watches.WatchAsync(Range, 5, cancellationToken);
        await using var firstWatch = first.GetAsyncEnumerator(cancellationToken);
        await using var secondWatch = second.GetAsyncEnumerator(cancellationToken);

        var firstMoving = firstWatch.MoveNextAsync();
        var secondMoving = secondWatch.MoveNextAsync();
        await WriteLinesAsync(body, cancellationToken, Created);
        await WriteLinesAsync(body, cancellationToken, Compacted);

        var firstMoved = await firstMoving;
        Assert.True(firstMoved);
        Assert.True(firstWatch.Current.IsResync);
        var firstWatchEnded = await firstWatch.MoveNextAsync();
        Assert.False(firstWatchEnded);
        var secondMoved = await secondMoving;
        Assert.True(secondMoved);
        Assert.True(secondWatch.Current.IsResync);
        var secondWatchEnded = await secondWatch.MoveNextAsync();
        Assert.False(secondWatchEnded);
        var streams = CountWatches(handler);
        Assert.Equal(1, streams);
    }

    [Fact]
    public async Task WatchAsync_AStreamEtcdEndsTwiceInARow_FailsEveryWatchOfIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var handler = new EtcdQueuedHandler();
        var body = handler.AnswerWritable();
        handler.AnswerLines(Ended);
        var server = EtcdScriptedServers.Create(Scope, handler);
        var watches = EtcdTestScope.CreateWatches(server);
        var first = watches.WatchAsync(Range, 5, cancellationToken);
        var second = watches.WatchAsync(Range, 5, cancellationToken);
        await using var firstWatch = first.GetAsyncEnumerator(cancellationToken);
        await using var secondWatch = second.GetAsyncEnumerator(cancellationToken);

        var firstMoving = firstWatch.MoveNextAsync();
        var secondMoving = secondWatch.MoveNextAsync();
        await WriteLinesAsync(body, cancellationToken, Ended);

        var firstFailure = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await firstMoving
        );
        var secondFailure = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await secondMoving
        );
        Assert.Equal(EtcdWatchCursor.CanceledMessage, firstFailure.Message);
        Assert.Equal(EtcdWatchCursor.CanceledMessage, secondFailure.Message);
        var streams = CountWatches(handler);
        Assert.Equal(2, streams);
    }

    #endregion

    #region ReadAsync Tests

    [Fact]
    public async Task ReadAsync_NullRange_Throws()
    {
        var (_, watches) = Setup.CreateUnreached();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await watches.ReadAsync(null!, false, TestContext.Current.CancellationToken)
        );

        Assert.Equal("range", exception.ParamName);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    public async Task ReadAsync_CountOnly_ReadsTheCountAndTheRevision(string release)
    {
        var (server, watches) = Setup.Create(release);
        var cancellationToken = TestContext.Current.CancellationToken;
        var key = EtcdTestScope.NewKey("watches");
        var put = new EtcdPutRequest { Key = key, Value = [1] };
        var written = await server.PutAsync(put, cancellationToken);
        var range = new EtcdWatchRange(key, null);

        var counted = await watches.ReadAsync(range, true, cancellationToken);
        var read = await watches.ReadAsync(range, false, cancellationToken);

        Assert.Equal(1L, counted.Count);
        Assert.Empty(counted.Kvs);
        Assert.True(counted.Header?.Revision >= written.Header?.Revision);
        var held = Assert.Single(read.Kvs);
        Assert.Equal([1], held.Value);
    }

    #endregion

    #region ReadPresentRevisionAsync Tests

    [Fact]
    public async Task ReadPresentRevisionAsync_NullRange_Throws()
    {
        var (_, watches) = Setup.CreateUnreached();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await watches.ReadPresentRevisionAsync(null!, TestContext.Current.CancellationToken)
        );

        Assert.Equal("range", exception.ParamName);
    }

    [Fact]
    public async Task ReadPresentRevisionAsync_ARangeWithNoKey_ReadsNull()
    {
        var server = EtcdScriptedServers.Create(Scope, """{"header":{"revision":"5"}}""");
        var watches = EtcdTestScope.CreateWatches(server);

        var revision = await watches.ReadPresentRevisionAsync(
            Range,
            TestContext.Current.CancellationToken
        );

        Assert.Null(revision);
    }

    [Fact]
    public async Task ReadPresentRevisionAsync_ARangeWithAKey_ReadsTheRevisionOfTheRead()
    {
        var server = EtcdScriptedServers.Create(
            Scope,
            """{"header":{"revision":"5"},"count":"1"}"""
        );
        var watches = EtcdTestScope.CreateWatches(server);

        var revision = await watches.ReadPresentRevisionAsync(
            Range,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(5L, revision);
    }

    [Fact]
    public async Task ReadPresentRevisionAsync_AKeyWithNoRevision_IsUnavailableAndKnown()
    {
        var server = EtcdScriptedServers.Create(Scope, """{"count":"1"}""");
        var watches = EtcdTestScope.CreateWatches(server);

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await watches.ReadPresentRevisionAsync(Range, TestContext.Current.CancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Contains(EtcdRecordRequests.NoRevisionMessage, exception.Message);
    }

    #endregion

    #region WaitForDeletionAsync Tests

    [Fact]
    public async Task WaitForDeletionAsync_NullRange_Throws()
    {
        var (_, watches) = Setup.CreateUnreached();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await watches.WaitForDeletionAsync(
                null!,
                ReadNothingAsync,
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal("range", exception.ParamName);
    }

    [Fact]
    public async Task WaitForDeletionAsync_NullRead_Throws()
    {
        var (_, watches) = Setup.CreateUnreached();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await watches.WaitForDeletionAsync(Range, null!, TestContext.Current.CancellationToken)
        );

        Assert.Equal("read", exception.ParamName);
    }

    [Fact]
    public async Task WaitForDeletionAsync_NothingToWaitFor_SendsNoRequest()
    {
        var handler = new EtcdScriptedHandler();
        var server = EtcdScriptedServers.Create(Scope, handler);
        var watches = EtcdTestScope.CreateWatches(server);

        await watches.WaitForDeletionAsync(
            Range,
            ReadNothingAsync,
            TestContext.Current.CancellationToken
        );

        Assert.Empty(handler.Uris);
    }

    [Fact]
    public async Task WaitForDeletionAsync_AWriteThenACompaction_ReadsAgainAndWaitsForTheDeletion()
    {
        var first =
            """{"result":{"header":{"revision":"4"},"created":true}}"""
            + "\n"
            + """{"result":{"header":{"revision":"5"},"events":[{"kv":{"key":"ay8=","value":"AQ==","mod_revision":"5"}}]}}"""
            + "\n"
            + """{"result":{"header":{"revision":"6"},"canceled":true,"compact_revision":"6"}}"""
            + "\n";
        var second =
            """{"result":{"header":{"revision":"6"},"created":true}}"""
            + "\n"
            + """{"result":{"header":{"revision":"7"},"events":[{"type":"DELETE","kv":{"key":"ay8=","mod_revision":"7"}}]}}"""
            + "\n";
        var handler = new EtcdScriptedHandler(first, second);
        var server = EtcdScriptedServers.Create(Scope, handler);
        var watches = EtcdTestScope.CreateWatches(server);
        var reads = 0;

        ValueTask<long?> ReadHeldAsync(CancellationToken cancellationToken)
        {
            reads++;
            return ValueTask.FromResult<long?>(reads == 1 ? 4 : 6);
        }

        await watches.WaitForDeletionAsync(
            Range,
            ReadHeldAsync,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(2, reads);
        Assert.Collection(
            handler.Uris,
            uri => Assert.Equal("/v3/watch", uri?.AbsolutePath),
            uri => Assert.Equal("/v3/watch", uri?.AbsolutePath)
        );
        Assert.Collection(
            handler.Bodies,
            body => Assert.Contains("\"start_revision\":\"5\"", body, StringComparison.Ordinal),
            body => Assert.Contains("\"start_revision\":\"7\"", body, StringComparison.Ordinal)
        );
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task WaitForDeletionAsync_AKeyDeletedAfterTheRead_CompletesAtTheDeletion(
        string release
    )
    {
        var (server, watches) = Setup.Create(release);
        var cancellationToken = TestContext.Current.CancellationToken;
        var key = EtcdTestScope.NewKey("watches");
        var range = new EtcdWatchRange(key, null);
        var put = new EtcdPutRequest { Key = key, Value = [1] };
        var delete = new EtcdDeleteRangeRequest { Key = key };
        await server.PutAsync(put, cancellationToken);
        var held = await watches.ReadPresentRevisionAsync(range, cancellationToken);
        await server.DeleteRangeAsync(delete, cancellationToken);
        var reads = 0;

        ValueTask<long?> ReadHeldAsync(CancellationToken token)
        {
            reads++;
            return ValueTask.FromResult(held);
        }

        await watches.WaitForDeletionAsync(range, ReadHeldAsync, cancellationToken);

        Assert.NotNull(held);
        Assert.Equal(1, reads);
    }

    [Fact]
    public async Task WaitForDeletionAsync_AWatchEtcdEndsTwiceInARow_ThrowsWithoutReadingAgain()
    {
        const string canceled =
            "{\"result\":{\"header\":{},\"created\":true,\"canceled\":true,\"cancel_reason\":\"permission denied\"}}\n";
        var handler = new EtcdScriptedHandler(canceled, canceled);
        var server = EtcdScriptedServers.Create(Scope, handler);
        var watches = EtcdTestScope.CreateWatches(server);
        var reads = 0;

        ValueTask<long?> ReadHeldAsync(CancellationToken cancellationToken)
        {
            reads++;
            return ValueTask.FromResult<long?>(4);
        }

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await watches.WaitForDeletionAsync(
                Range,
                ReadHeldAsync,
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.Equal(EtcdWatchCursor.CanceledMessage, exception.Message);
        Assert.Equal(1, reads);
    }

    [Fact]
    public async Task WaitForDeletionAsync_ACanceledToken_ThrowsBeforeTheWatch()
    {
        var handler = new EtcdScriptedHandler();
        var server = EtcdScriptedServers.Create(Scope, handler);
        var watches = EtcdTestScope.CreateWatches(server);
        var canceled = new CancellationToken(canceled: true);
        var reads = 0;

        ValueTask<long?> ReadHeldAsync(CancellationToken cancellationToken)
        {
            reads++;
            return ValueTask.FromResult<long?>(4);
        }

        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await watches.WaitForDeletionAsync(Range, ReadHeldAsync, canceled)
        );

        Assert.Equal(1, reads);
        Assert.Empty(handler.Uris);
    }

    #endregion
}
