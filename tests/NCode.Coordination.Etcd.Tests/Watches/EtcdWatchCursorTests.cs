// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Logging;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Watches.Tests;

public sealed class EtcdWatchCursorTests(EtcdServers servers) : IDisposable
{
    private const string Created =
        "{\"result\":{\"header\":{\"revision\":\"4\"},\"created\":true}}";

    private static Uri First { get; } = new("http://127.0.0.1:2379/");

    private static Uri Second { get; } = new("http://127.0.0.2:2379/");

    private static TimeSpan CheckInterval { get; } = TimeSpan.FromSeconds(1);

    private static byte[] Key { get; } = "k/"u8.ToArray();

    private static EtcdWatchRange Range { get; } = new(Key, null);

    private static string Changed(long revision) =>
        $$$"""{"result":{"header":{"revision":"{{{revision}}}"},"events":[{"kv":{"key":"ay8=","mod_revision":"{{{revision}}}"}}]}}""";

    private EtcdQueuedHandler Handler { get; } = new();

    private RecordingLogger Logger { get; } = new();

    private EtcdTestScope Scope { get; } = new();

    private EtcdServiceSetup<EtcdServer> Setup { get; } = new(servers, (server, _, _) => server);

    public void Dispose()
    {
        Scope.Dispose();
        Setup.Dispose();
    }

    private EtcdServer CreateServer(int maxResponseBytes = EtcdSettings.DefaultMaxResponseBytes)
    {
        var client = new HttpClient(Handler) { Timeout = Timeout.InfiniteTimeSpan };
        var transport = EtcdTransport.FromHostClient(client);
        var settings = new EtcdSettings([First, Second], EtcdTestScope.KeyPrefix)
        {
            WatchCheckInterval = CheckInterval,
            MaxResponseBytes = maxResponseBytes,
        };
        var server = new EtcdServer(transport, settings, null);
        Scope.Own(server);
        Scope.Own(transport);
        Scope.Own(client);
        return server;
    }

    private EtcdWatchCursor CreateCursor(
        TimeProvider time,
        long start = 5,
        int maxResponseBytes = EtcdSettings.DefaultMaxResponseBytes
    )
    {
        var server = CreateServer(maxResponseBytes);

        return new EtcdWatchCursor(server, time, Logger, Range, start);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullServer_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdWatchCursor(null!, TimeProvider.System, Logger, Range, 1)
        );

        Assert.Equal("server", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullTime_Throws()
    {
        var server = CreateServer();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdWatchCursor(server, null!, Logger, Range, 1)
        );

        Assert.Equal("time", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullLogger_Throws()
    {
        var server = CreateServer();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdWatchCursor(server, TimeProvider.System, null!, Range, 1)
        );

        Assert.Equal("logger", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullRange_Throws()
    {
        var server = CreateServer();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdWatchCursor(server, TimeProvider.System, NullLogger.Instance, null!, 1)
        );

        Assert.Equal("range", exception.ParamName);
    }

    #endregion

    #region NextAsync Tests

    [Fact]
    public async Task NextAsync_AStreamThatEndsAfterAChange_OpensAgainAfterItOnTheNextEndpoint()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var five = Changed(5);
        var six = Changed(6);
        Handler.AnswerLines(Created, five);
        Handler.AnswerLines(six);
        await using var cursor = CreateCursor(TimeProvider.System);

        var first = await cursor.NextAsync(cancellationToken);
        var second = await cursor.NextAsync(cancellationToken);

        var firstChange = Assert.Single(first.Events);
        Assert.Equal(5L, firstChange.Kv?.ModRevision);
        var secondChange = Assert.Single(second.Events);
        Assert.Equal(6L, secondChange.Kv?.ModRevision);
        Assert.Equal(7L, cursor.Next);
        Assert.Collection(
            Handler.Uris,
            uri => Assert.Equal("http://127.0.0.1:2379/v3/watch", uri?.AbsoluteUri),
            uri => Assert.Equal("http://127.0.0.2:2379/v3/watch", uri?.AbsoluteUri)
        );
        Assert.Collection(
            Handler.Bodies,
            body => Assert.Contains("\"start_revision\":\"5\"", body, StringComparison.Ordinal),
            body => Assert.Contains("\"start_revision\":\"6\"", body, StringComparison.Ordinal)
        );
        Assert.Equal([EventIds.WatchStreamFailed], Logger.EventIds);
    }

    [Fact]
    public async Task NextAsync_AProgressNotification_OpensAgainAfterItsRevision()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var ten = Changed(10);
        Handler.AnswerLines(Created, "{\"result\":{\"header\":{\"revision\":\"9\"}}}");
        Handler.AnswerLines(ten);
        await using var cursor = CreateCursor(TimeProvider.System);

        var batch = await cursor.NextAsync(cancellationToken);

        var change = Assert.Single(batch.Events);
        Assert.Equal(10L, change.Kv?.ModRevision);
        var resumed = Handler.Bodies.Last();
        Assert.Contains("\"start_revision\":\"10\"", resumed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NextAsync_ACompactedRevision_ReturnsCompacted()
    {
        Handler.AnswerLines(
            Created,
            "{\"result\":{\"header\":{},\"canceled\":true,\"compact_revision\":\"7\"}}"
        );
        await using var cursor = CreateCursor(TimeProvider.System);

        var batch = await cursor.NextAsync(TestContext.Current.CancellationToken);

        Assert.Same(EtcdWatchBatch.Compacted, batch);
        Assert.Single(Handler.Uris);
    }

    [Fact]
    public async Task NextAsync_AResponseOverTheLimit_LogsItAndReturnsCompacted()
    {
        var oversized = "{\"result\":{\"cancel_reason\":\"" + new string('x', 2_000) + "\"}}";
        Handler.AnswerLines(Created, oversized);
        await using var cursor = CreateCursor(TimeProvider.System, maxResponseBytes: 1_024);

        var batch = await cursor.NextAsync(TestContext.Current.CancellationToken);

        Assert.Same(EtcdWatchBatch.Compacted, batch);
        Assert.Single(Handler.Uris);
        Assert.Equal([EventIds.WatchResponseTooLong], Logger.EventIds);
    }

    [Theory]
    [InlineData("{\"type\":\"PUT\"}")]
    [InlineData("{\"kv\":{\"mod_revision\":\"5\"}}")]
    public async Task NextAsync_AChangeWithoutItsKey_LogsItAndReturnsCompacted(string change)
    {
        var response = $$$"""{"result":{"header":{"revision":"5"},"events":[{{{change}}}]}}""";
        Handler.AnswerLines(Created, response);
        await using var cursor = CreateCursor(TimeProvider.System);

        var batch = await cursor.NextAsync(TestContext.Current.CancellationToken);

        Assert.Single(Handler.Uris);
        Assert.Same(EtcdWatchBatch.Compacted, batch);
        Assert.Equal([EventIds.WatchEventUnreadable], Logger.EventIds);
    }

    [Fact]
    public async Task NextAsync_ACancelThenACreation_ReadsTheChanges()
    {
        const string canceled =
            "{\"result\":{\"header\":{},\"created\":true,\"canceled\":true,\"cancel_reason\":\"invalid auth token\"}}";
        var five = Changed(5);
        Handler.AnswerLines(canceled);
        Handler.AnswerLines(Created, five);
        await using var cursor = CreateCursor(TimeProvider.System);

        var batch = await cursor.NextAsync(TestContext.Current.CancellationToken);

        var change = Assert.Single(batch.Events);
        Assert.Equal(5L, change.Kv?.ModRevision);
        Assert.Equal(2, Handler.Uris.Count);
    }

    [Fact]
    public async Task NextAsync_TwoCancelsInARow_Throws()
    {
        const string canceled =
            "{\"result\":{\"header\":{},\"created\":true,\"canceled\":true,\"cancel_reason\":\"permission denied\"}}";
        Handler.AnswerLines(canceled);
        Handler.AnswerLines(canceled);
        await using var cursor = CreateCursor(TimeProvider.System);

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await cursor.NextAsync(TestContext.Current.CancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdWatchCursor.CanceledMessage, exception.Message);
    }

    [Fact]
    public async Task NextAsync_AFailedOpening_PausesThenOpensOnTheNextEndpoint()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var time = new EtcdSteppedTime();
        var five = Changed(5);
        Handler.Refuse();
        Handler.AnswerLines(Created, five);
        await using var cursor = CreateCursor(time);

        var next = cursor.NextAsync(cancellationToken).AsTask();
        await time.StepAsync(EtcdWatchCursor.ResumePause, cancellationToken);
        var batch = await next;

        var change = Assert.Single(batch.Events);
        Assert.Equal(5L, change.Kv?.ModRevision);
        var resumed = Handler.Uris.Last();
        Assert.Equal("http://127.0.0.2:2379/v3/watch", resumed?.AbsoluteUri);
        Assert.Equal([EventIds.WatchStreamFailed], Logger.EventIds);
    }

    [Fact]
    public async Task NextAsync_AStreamBehindItsCheck_MovesItToTheNextEndpoint()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var time = new EtcdSteppedTime();
        var nine = Changed(9);
        Handler.AnswerOpen();
        Handler.Answer(
            HttpStatusCode.OK,
            "{\"header\":{\"revision\":\"9\"},\"kvs\":[{\"key\":\"ay94\",\"mod_revision\":\"6\"}]}"
        );
        Handler.AnswerLines(Created, nine);
        await using var cursor = CreateCursor(time);

        var next = cursor.NextAsync(cancellationToken).AsTask();
        await time.StepAsync(CheckInterval, cancellationToken);
        await time.StepAsync(CheckInterval, cancellationToken);
        await time.StepAsync(EtcdWatchCursor.ResumePause, cancellationToken);
        var batch = await next;

        var change = Assert.Single(batch.Events);
        Assert.Equal(9L, change.Kv?.ModRevision);
        Assert.Collection(
            Handler.Uris,
            uri => Assert.Equal("http://127.0.0.1:2379/v3/watch", uri?.AbsoluteUri),
            uri => Assert.Equal("http://127.0.0.1:2379/v3/kv/range", uri?.AbsoluteUri),
            uri => Assert.Equal("http://127.0.0.2:2379/v3/watch", uri?.AbsoluteUri)
        );
        var check = Handler.Bodies.ElementAt(1);
        Assert.Equal(
            "{\"key\":\"ay8=\",\"limit\":\"1\",\"min_mod_revision\":\"5\",\"keys_only\":true,\"sort_order\":\"DESCEND\",\"sort_target\":\"MOD\"}",
            check
        );
        Assert.Equal([EventIds.WatchStreamStalled], Logger.EventIds);
    }

    [Fact]
    public async Task NextAsync_ACheckThatFails_MovesTheStreamToTheNextEndpoint()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var time = new EtcdSteppedTime();
        var five = Changed(5);
        Handler.AnswerOpen();
        Handler.Answer(
            HttpStatusCode.ServiceUnavailable,
            "{\"code\":14,\"message\":\"no leader\"}"
        );
        Handler.AnswerLines(Created, five);
        await using var cursor = CreateCursor(time);

        var next = cursor.NextAsync(cancellationToken).AsTask();
        await time.StepAsync(CheckInterval, cancellationToken);
        await time.StepAsync(EtcdWatchCursor.ResumePause, cancellationToken);
        var batch = await next;

        var change = Assert.Single(batch.Events);
        Assert.Equal(5L, change.Kv?.ModRevision);
        var resumed = Handler.Uris.Last();
        Assert.Equal("http://127.0.0.2:2379/v3/watch", resumed?.AbsoluteUri);
        Assert.Equal([EventIds.WatchCheckFailed], Logger.EventIds);
    }

    [Fact]
    public async Task NextAsync_ACheckThatFindsNoChange_LeavesTheStreamOpen()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var time = new EtcdSteppedTime();
        Handler.AnswerOpen();
        Handler.Answer(HttpStatusCode.OK, "{\"header\":{\"revision\":\"9\"}}");
        Handler.Answer(HttpStatusCode.OK, "{\"header\":{\"revision\":\"9\"}}");
        await using var cursor = CreateCursor(time);

        var next = cursor.NextAsync(cancellationToken).AsTask();
        await time.StepAsync(CheckInterval, cancellationToken);
        await time.StepAsync(CheckInterval, cancellationToken);
        await time.StepAsync(TimeSpan.Zero, cancellationToken);

        Assert.False(next.IsCompleted);
        Assert.Equal(3, Handler.Uris.Count);
        Assert.Empty(Logger.EventIds);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task NextAsync_AQuietRangeWhileOtherKeysChange_LeavesTheStreamOpen(string release)
    {
        var (server, _) = Setup.Create(release);
        var cancellationToken = TestContext.Current.CancellationToken;
        var time = new EtcdSteppedTime();
        var prefix = EtcdTestScope.NewKey("cursor");
        byte[] inside = [.. prefix, (byte)'a'];
        var end = EtcdKeys.RangeEnd(prefix);
        var outside = EtcdTestScope.NewKey("cursor");
        var putInside = new EtcdPutRequest { Key = inside, Value = [1] };
        var putOutside = new EtcdPutRequest { Key = outside, Value = [2] };
        var written = await server.PutAsync(putInside, cancellationToken);
        await server.PutAsync(putOutside, cancellationToken);
        var revision = written.Header?.Revision ?? 0;
        var range = new EtcdWatchRange(prefix, end);
        var interval = server.Settings.WatchCheckInterval;
        await using var cursor = new EtcdWatchCursor(server, time, Logger, range, revision + 1);

        var next = cursor.NextAsync(cancellationToken).AsTask();
        await time.StepAsync(interval, cancellationToken);
        await time.StepAsync(interval, cancellationToken);
        await time.StepAsync(TimeSpan.Zero, cancellationToken);

        Assert.False(next.IsCompleted);
        Assert.Empty(Logger.EventIds);
    }

    [Fact]
    public async Task NextAsync_WhenCanceled_Throws()
    {
        var canceled = new CancellationToken(canceled: true);
        await using var cursor = CreateCursor(TimeProvider.System);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await cursor.NextAsync(canceled)
        );
    }

    #endregion

    /// <summary>
    /// Records the event id of each entry, from any thread.
    /// </summary>
    private sealed class RecordingLogger : ILogger
    {
        private ConcurrentQueue<int> Entries { get; } = new();

        public int[] EventIds => [.. Entries];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => Entries.Enqueue(eventId.Id);
    }
}
