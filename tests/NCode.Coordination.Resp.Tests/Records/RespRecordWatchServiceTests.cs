// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Resp.Keys;
using NCode.Coordination.Resp.Logging;
using NCode.Coordination.Resp.Server;
using NCode.Coordination.Resp.Tests.Servers;
using StackExchange.Redis;

namespace NCode.Coordination.Resp.Records.Tests;

public sealed class RespRecordWatchServiceTests(RespServers servers)
{
    /// <summary>
    /// A record reader that writes a record again before each of its first reads, so that a watch which reads the
    /// record finds it at a later revision than the one that woke the watch.
    /// </summary>
    /// <param name="inner">The record service that every read delegates to.</param>
    /// <param name="lifetime">The lifetime that each rewrite gives the record.</param>
    /// <param name="rewrites">How many reads write the first key again first.</param>
    private sealed class RewritingRecordReader(
        RespRecordService inner,
        RecordLifetime lifetime,
        int rewrites
    ) : IRespRecordReader
    {
        /// <summary>
        /// The number of reads that have begun.
        /// </summary>
        private int _reads;

        /// <summary>
        /// Gets the record service that every read delegates to.
        /// </summary>
        private RespRecordService Inner { get; } = inner;

        /// <summary>
        /// Gets the lifetime that each rewrite gives the record.
        /// </summary>
        private RecordLifetime Lifetime { get; } = lifetime;

        /// <summary>
        /// Gets how many reads write the first key again first.
        /// </summary>
        private int Rewrites { get; } = rewrites;

        /// <inheritdoc />
        public async ValueTask<IReadOnlyList<StoredRecord?>> ReadManyAsync(
            Keyspace keyspace,
            IReadOnlyList<CoordinationKey> keys,
            CancellationToken cancellationToken
        )
        {
            var number = Interlocked.Increment(ref _reads);
            if (number <= Rewrites)
            {
                var current = await Inner.ReadAsync(keys[0], null, cancellationToken);
                if (current is not null)
                {
                    var text = string.Create(CultureInfo.InvariantCulture, $"rewrite-{number}");
                    var value = Encoding.UTF8.GetBytes(text);
                    await Inner.CompareAndSwapAsync(
                        keys[0],
                        current.Revision,
                        value,
                        Lifetime,
                        null,
                        cancellationToken
                    );
                }
            }

            return await Inner.ReadManyAsync(keyspace, keys, cancellationToken);
        }
    }

    /// <summary>
    /// A record reader that records the keys of each call and holds its first call until it is released, so that
    /// events queue behind that call.
    /// </summary>
    /// <param name="inner">The record service that every read delegates to.</param>
    private sealed class GatedRecordReader(RespRecordService inner) : IRespRecordReader
    {
        /// <summary>
        /// The keys of each call that has begun, in order.
        /// </summary>
        private List<IReadOnlyList<CoordinationKey>> CallList { get; } = [];

        /// <summary>
        /// Guards <see cref="CallList" />.
        /// </summary>
        private Lock Gate { get; } = new();

        /// <summary>
        /// Gets the record service that every read delegates to.
        /// </summary>
        private RespRecordService Inner { get; } = inner;

        /// <summary>
        /// Completes when the first call begins.
        /// </summary>
        private TaskCompletionSource Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// Completes when the first call may go on.
        /// </summary>
        private TaskCompletionSource Gated { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// Gets the keys of each call that has begun, in order.
        /// </summary>
        public IReadOnlyList<IReadOnlyList<CoordinationKey>> Calls
        {
            get
            {
                lock (Gate)
                {
                    return [.. CallList];
                }
            }
        }

        /// <summary>
        /// Gets a task that completes when the first call begins.
        /// </summary>
        public Task FirstCallStarted => Started.Task;

        /// <summary>
        /// Lets the first call go on.
        /// </summary>
        public void Release() => Gated.TrySetResult();

        /// <inheritdoc />
        public async ValueTask<IReadOnlyList<StoredRecord?>> ReadManyAsync(
            Keyspace keyspace,
            IReadOnlyList<CoordinationKey> keys,
            CancellationToken cancellationToken
        )
        {
            bool first;
            lock (Gate)
            {
                first = CallList.Count == 0;
                CallList.Add([.. keys]);
            }

            if (first)
            {
                Started.TrySetResult();
                await Gated.Task.WaitAsync(cancellationToken);
            }

            return await Inner.ReadManyAsync(keyspace, keys, cancellationToken);
        }
    }

    /// <summary>
    /// A record reader that finds no record and records the number of keys of each call.
    /// </summary>
    private sealed class RecordingRecordReader : IRespRecordReader
    {
        /// <summary>
        /// Gets the number of keys of each call, in order.
        /// </summary>
        public List<int> Counts { get; } = [];

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<StoredRecord?>> ReadManyAsync(
            Keyspace keyspace,
            IReadOnlyList<CoordinationKey> keys,
            CancellationToken cancellationToken
        )
        {
            Counts.Add(keys.Count);
            IReadOnlyList<StoredRecord?> records = [.. keys.Select(_ => (StoredRecord?)null)];

            return ValueTask.FromResult(records);
        }
    }

    /// <summary>
    /// A record reader that finds the records it is given, by key, and records the keys of each call.
    /// </summary>
    /// <param name="records">The record of each key the reader finds.</param>
    private sealed class CannedRecordReader(
        IReadOnlyDictionary<CoordinationKey, StoredRecord> records
    ) : IRespRecordReader
    {
        /// <summary>
        /// Gets the record of each key the reader finds.
        /// </summary>
        private IReadOnlyDictionary<CoordinationKey, StoredRecord> Records { get; } = records;

        /// <summary>
        /// Gets the keys of each call, in order.
        /// </summary>
        public List<IReadOnlyList<CoordinationKey>> Calls { get; } = [];

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<StoredRecord?>> ReadManyAsync(
            Keyspace keyspace,
            IReadOnlyList<CoordinationKey> keys,
            CancellationToken cancellationToken
        )
        {
            Calls.Add([.. keys]);
            IReadOnlyList<StoredRecord?> found =
            [
                .. keys.Select(key => Records.GetValueOrDefault(key)),
            ];

            return ValueTask.FromResult(found);
        }
    }

    /// <summary>
    /// A record reader whose first call finds no record and whose later calls fail.
    /// </summary>
    private sealed class FailingRecordReader : IRespRecordReader
    {
        /// <summary>
        /// The number of calls that have begun.
        /// </summary>
        private int _calls;

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<StoredRecord?>> ReadManyAsync(
            Keyspace keyspace,
            IReadOnlyList<CoordinationKey> keys,
            CancellationToken cancellationToken
        )
        {
            var call = Interlocked.Increment(ref _calls);
            if (call > 1)
            {
                var failure = new CoordinationException(
                    CoordinationErrorCodes.Unavailable,
                    false,
                    "The test's server is unavailable."
                );

                return ValueTask.FromException<IReadOnlyList<StoredRecord?>>(failure);
            }

            IReadOnlyList<StoredRecord?> found = [.. keys.Select(_ => (StoredRecord?)null)];

            return ValueTask.FromResult(found);
        }
    }

    /// <summary>
    /// A record reader whose every call first queues a check on the watch's channel and then fails, so that the
    /// channel's reader checks right after the failed read.
    /// </summary>
    /// <param name="signals">The queue of the signals that the watch's channel reader reads.</param>
    private sealed class FailingCheckedRecordReader(Channel<RespSignal> signals) : IRespRecordReader
    {
        /// <summary>
        /// Gets the queue of the signals that the watch's channel reader reads.
        /// </summary>
        private Channel<RespSignal> Signals { get; } = signals;

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<StoredRecord?>> ReadManyAsync(
            Keyspace keyspace,
            IReadOnlyList<CoordinationKey> keys,
            CancellationToken cancellationToken
        )
        {
            var check = RespSignal.Check;
            Signals.Writer.TryWrite(check);
            var failure = new CoordinationException(
                CoordinationErrorCodes.Unavailable,
                false,
                "The test's server is unavailable."
            );

            return ValueTask.FromException<IReadOnlyList<StoredRecord?>>(failure);
        }
    }

    /// <summary>
    /// Creates a watch service over a connection that never connects, reading its records through a reader made from
    /// the service's record table.
    /// </summary>
    /// <param name="createReader">Creates the reader from the record table.</param>
    /// <param name="logger">The logger of the watch service.</param>
    private static RespRecordWatchService CreateWatches(
        Func<RespRecordTable, IRespRecordReader> createReader,
        ILogger<RespRecordWatchService> logger
    )
    {
        var failure = new RedisConnectionException(
            ConnectionFailureType.UnableToConnect,
            CommandFlags.None,
            "unreachable",
            null,
            CommandStatus.Unknown
        );
        var connection = new RespConnection(
            _ => ValueTask.FromException<IConnectionMultiplexer>(failure),
            owned: false
        );
        var profile = RespProfiles.Valkey;
        var server = new RespServer(connection);
        var table = new RespRecordTable(server, profile);
        var interval = TimeSpan.FromMinutes(1);
        var schedule = new RespCheckSchedule(interval, TimeProvider.System);
        var subscriptions = new RespSubscriptions(
            connection,
            profile,
            schedule,
            NullLoggerFactory.Instance
        );
        var reader = createReader(table);

        return new RespRecordWatchService(table, reader, subscriptions, logger);
    }

    /// <summary>
    /// Creates a watch service over a connection that never connects, reading its records through the given reader.
    /// </summary>
    /// <param name="reader">The reader that reads the records.</param>
    /// <param name="logger">The logger of the watch service.</param>
    private static RespRecordWatchService CreateWatches(
        IRespRecordReader reader,
        ILogger<RespRecordWatchService> logger
    ) => CreateWatches(_ => reader, logger);

    private static (RespChannelReader Reader, Channel<RespSignal> Signals) CreateChannelReader(
        params long[] numbers
    )
    {
        var signals = Channel.CreateUnbounded<RespSignal>();
        var time = new FakeTimeProvider();
        var pending = new Queue<long>(numbers);
        var reader = new RespChannelReader(
            signals.Reader,
            _ =>
            {
                var number = pending.Dequeue();

                return ValueTask.FromResult(number);
            },
            time,
            null,
            NullLogger<RespChannelReader>.Instance
        );

        return (reader, signals);
    }

    private static async Task WriteAsync(
        Channel<RespSignal> signals,
        string text,
        CancellationToken cancellationToken
    )
    {
        var signal = RespSignal.ForMessage((RedisValue)text);
        await signals.Writer.WriteAsync(signal, cancellationToken);
    }

    private static Keyspace CreateKeyspace()
    {
        var id = Guid.NewGuid();
        var segment = KeySegment.FromGuid(id);

        return new Keyspace("resp-tests", segment);
    }

    private static async Task<ConnectionMultiplexer> ConnectAsync(
        string endpoint,
        CancellationToken cancellationToken
    )
    {
        var connecting = ConnectionMultiplexer.ConnectAsync(endpoint);

        return await connecting.WaitAsync(cancellationToken);
    }

    private static (RespRecordService Records, RespRecordWatchService Watches) CreateServices(
        IConnectionMultiplexer multiplexer,
        RespProfile profile,
        Func<RespRecordService, IRespRecordReader>? decorate = null
    )
    {
        var connection = new RespConnection(_ => ValueTask.FromResult(multiplexer), owned: false);

        var server = new RespServer(connection);
        var table = new RespRecordTable(server, profile);
        var checkInterval = TimeSpan.FromMilliseconds(200);
        var schedule = new RespCheckSchedule(checkInterval, TimeProvider.System);
        var subscriptions = new RespSubscriptions(
            connection,
            profile,
            schedule,
            NullLoggerFactory.Instance
        );
        var records = new RespRecordService(table);
        var watched = decorate is null ? (IRespRecordReader)records : decorate(records);

        return (
            records,
            new RespRecordWatchService(
                table,
                watched,
                subscriptions,
                NullLogger<RespRecordWatchService>.Instance
            )
        );
    }

    private static RedisChannel WatchChannel(Keyspace keyspace, RespProfile profile)
    {
        var name = RespRecordTable.WatchChannel(keyspace);

        return profile.ShardedChannels ? RedisChannel.Sharded(name) : RedisChannel.Literal(name);
    }

    private static async Task<string> ReadMessageAsync(
        ChannelMessageQueue queue,
        CancellationToken cancellationToken
    )
    {
        var timeout = TimeSpan.FromSeconds(15);
        var reading = queue.ReadAsync(cancellationToken);
        var task = reading.AsTask();
        var message = await task.WaitAsync(timeout, cancellationToken);
        var text = (string?)message.Message;
        Assert.NotNull(text);

        return text;
    }

    private static async Task AssertQueuedEventsAreReadTogetherAsync(
        string endpoint,
        RespProfile profile
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var multiplexer = await ConnectAsync(endpoint, cancellationToken);
        GatedRecordReader? reader = null;
        var (records, watches) = CreateServices(multiplexer, profile, inner =>
            reader = new GatedRecordReader(inner)
        );
        Assert.NotNull(reader);
        var keyspace = CreateKeyspace();
        var prefix = keyspace.CreateKey("watched");
        var a = keyspace.CreateKey("watched", "a");
        var b = keyspace.CreateKey("watched", "b");
        var c = keyspace.CreateKey("watched", "c");
        var d = keyspace.CreateKey("watched", "d");
        var hour = TimeSpan.FromHours(1);
        var timeToLive = new TimeToLive(hour);
        var lifetime = RecordLifetime.ForTimeToLive(timeToLive);
        var value = "v"u8.ToArray();
        var subscriber = multiplexer.GetSubscriber();
        var channel = WatchChannel(keyspace, profile);
        var observer = await subscriber.SubscribeAsync(channel);
        var stream = watches.WatchPrefixAsync(prefix, null, null, cancellationToken);
        await using var enumerator = stream.GetAsyncEnumerator(cancellationToken);
        var start = await NextAsync(enumerator, cancellationToken);
        Assert.Equal(RecordChangeKind.Resync, start.Kind);

        var createdA = await records.CreateAsync(a, value, lifetime, null, cancellationToken);
        var moving = enumerator.MoveNextAsync().AsTask();
        var timeout = TimeSpan.FromSeconds(15);
        await reader.FirstCallStarted.WaitAsync(timeout, cancellationToken);
        var createdB = await records.CreateAsync(b, value, lifetime, null, cancellationToken);
        var createdC = await records.CreateAsync(c, value, lifetime, null, cancellationToken);
        var createdD = await records.CreateAsync(d, value, lifetime, null, cancellationToken);
        var last = string.Empty;
        for (var index = 0; index < 4; index++)
        {
            last = await ReadMessageAsync(observer, cancellationToken);
        }

        await observer.UnsubscribeAsync();
        reader.Release();
        var moved = await moving.WaitAsync(timeout, cancellationToken);
        Assert.True(moved);
        var first = enumerator.Current;
        var second = await NextAsync(enumerator, cancellationToken);
        var third = await NextAsync(enumerator, cancellationToken);
        var fourth = await NextAsync(enumerator, cancellationToken);

        Assert.True(createdA.IsWritten);
        Assert.True(createdB.IsWritten);
        Assert.True(createdC.IsWritten);
        Assert.True(createdD.IsWritten);
        var name = RespKeys.Name(d);
        var expectedLine = $"w{name}";
        Assert.EndsWith(expectedLine, last);
        RecordChange[] changes = [first, second, third, fourth];
        CoordinationKey[] keys = [a, b, c, d];
        Revision[] revisions =
        [
            createdA.Revision,
            createdB.Revision,
            createdC.Revision,
            createdD.Revision,
        ];
        for (var index = 0; index < changes.Length; index++)
        {
            Assert.Equal(RecordChangeKind.Written, changes[index].Kind);
            var record = changes[index].Record;
            Assert.NotNull(record);
            Assert.Equal(keys[index], record.Key);
            Assert.Equal(revisions[index], record.Revision);
        }

        var calls = reader.Calls;
        Assert.True(calls.Count < 4);
        Assert.Equal<CoordinationKey>([a], calls[0]);
        var laterKeys = calls.Skip(1).SelectMany(call => call).ToList();
        Assert.Equal<CoordinationKey>([b, c, d], laterKeys);
    }

    private static async Task<RecordChange> NextAsync(
        IAsyncEnumerator<RecordChange> enumerator,
        CancellationToken cancellationToken
    )
    {
        var timeout = TimeSpan.FromSeconds(15);
        var moving = enumerator.MoveNextAsync().AsTask();
        var moved = await moving.WaitAsync(timeout, cancellationToken);
        Assert.True(moved);

        return enumerator.Current;
    }

    private static async Task AssertExpiredRecordYieldsTheDeleteAtACheckAsync(
        string endpoint,
        RespProfile profile
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var multiplexer = await ConnectAsync(endpoint, cancellationToken);
        var (records, watches) = CreateServices(multiplexer, profile);
        var key = CreateKeyspace().CreateKey("a");
        var second = TimeSpan.FromSeconds(1);
        var timeToLive = new TimeToLive(second);
        var lifetime = RecordLifetime.ForTimeToLive(timeToLive);
        var value = "v"u8.ToArray();
        var created = await records.CreateAsync(key, value, lifetime, null, cancellationToken);
        Assert.True(created.IsWritten);
        var stream = watches.WatchKeyAsync(key, null, null, cancellationToken);
        await using var enumerator = stream.GetAsyncEnumerator(cancellationToken);

        var start = await NextAsync(enumerator, cancellationToken);
        Assert.Equal(RecordChangeKind.Resync, start.Kind);
        var change = await NextAsync(enumerator, cancellationToken);

        Assert.Equal(RecordChangeKind.Deleted, change.Kind);
        Assert.Equal(key, change.Key);
        Assert.True(change.Revision > created.Revision);
    }

    private static async Task AssertRecordReadAheadIsDeliveredAtItsEventAsync(
        string endpoint,
        RespProfile profile,
        CancellationToken cancellationToken
    )
    {
        await using var multiplexer = await ConnectAsync(endpoint, cancellationToken);
        var hour = TimeSpan.FromHours(1);
        var timeToLive = new TimeToLive(hour);
        var lifetime = RecordLifetime.ForTimeToLive(timeToLive);
        const int rewrites = 3;
        var (records, watches) = CreateServices(
            multiplexer,
            profile,
            inner => new RewritingRecordReader(inner, lifetime, rewrites)
        );
        var key = CreateKeyspace().CreateKey("a");
        var initial = "v0"u8.ToArray();
        var created = await records.CreateAsync(key, initial, lifetime, null, cancellationToken);
        Assert.True(created.IsWritten);
        Assert.NotNull(created.Revision);
        var stream = watches.WatchKeyAsync(key, null, null, cancellationToken);
        await using var enumerator = stream.GetAsyncEnumerator(cancellationToken);
        var start = await NextAsync(enumerator, cancellationToken);
        Assert.Equal(RecordChangeKind.Resync, start.Kind);

        var replacement = "v1"u8.ToArray();
        var swapped = await records.CompareAndSwapAsync(
            key,
            created.Revision,
            replacement,
            lifetime,
            null,
            cancellationToken
        );
        Assert.True(swapped.IsWritten);
        var change = await NextAsync(enumerator, cancellationToken);

        Assert.Equal(RecordChangeKind.Written, change.Kind);
        Assert.NotNull(change.Record);
        var expected = "rewrite-1"u8.ToArray();
        var actual = change.Record.Value.ToArray();
        Assert.Equal(expected, actual);
    }

    #region WatchKeyAsync Tests

    [RespServerFact]
    public Task WatchKeyAsync_Valkey_WhenTheRecordExpires_YieldsTheDeleteAtACheck() =>
        AssertExpiredRecordYieldsTheDeleteAtACheckAsync(servers.Valkey, RespProfiles.Valkey);

    [RespServerFact]
    public Task WatchKeyAsync_Garnet_WhenTheRecordExpires_YieldsTheDeleteAtACheck() =>
        AssertExpiredRecordYieldsTheDeleteAtACheckAsync(servers.Garnet, RespProfiles.Garnet);

    [RespServerFact]
    public Task WatchKeyAsync_Valkey_WhenTheKeyIsWrittenAgainBeforeEachRead_DeliversTheRecordReadAhead() =>
        AssertRecordReadAheadIsDeliveredAtItsEventAsync(
            servers.Valkey,
            RespProfiles.Valkey,
            TestContext.Current.CancellationToken
        );

    [RespServerFact]
    public Task WatchKeyAsync_Garnet_WhenTheKeyIsWrittenAgainBeforeEachRead_DeliversTheRecordReadAhead() =>
        AssertRecordReadAheadIsDeliveredAtItsEventAsync(
            servers.Garnet,
            RespProfiles.Garnet,
            TestContext.Current.CancellationToken
        );

    #endregion

    #region WatchPrefixAsync Tests

    [RespServerFact]
    public Task WatchPrefixAsync_Valkey_WhenEventsQueueBehindARead_ReadsTheirRecordsTogether() =>
        AssertQueuedEventsAreReadTogetherAsync(servers.Valkey, RespProfiles.Valkey);

    [RespServerFact]
    public Task WatchPrefixAsync_Garnet_WhenEventsQueueBehindARead_ReadsTheirRecordsTogether() =>
        AssertQueuedEventsAreReadTogetherAsync(servers.Garnet, RespProfiles.Garnet);

    #endregion

    #region TryReadManyAsync Tests

    [Fact]
    public async Task TryReadManyAsync_WhenThereAreMoreKeysThanOneCallReads_ReadsThemInCallsOf64()
    {
        var reader = new RecordingRecordReader();
        var logger = NullLogger<RespRecordWatchService>.Instance;
        var watches = CreateWatches(reader, logger);
        var keyspace = CreateKeyspace();
        const int count = 65;
        var keys = new List<CoordinationKey>(count);
        for (var index = 0; index < count; index++)
        {
            keys.Add(keyspace.CreateKey("k", index));
        }

        var (read, results) = await watches.TryReadManyAsync(
            keyspace,
            keys,
            TestContext.Current.CancellationToken
        );

        Assert.True(read);
        Assert.Equal(count, results.Count);
        Assert.Equal([64, 1], reader.Counts);
    }

    [Fact]
    public async Task TryReadManyAsync_WhenTheServerIsUnreachable_LogsTheReadFailureOnce()
    {
        var logger = new FakeLogger<RespRecordWatchService>();
        var watches = CreateWatches(table => new RespRecordService(table), logger);
        var keyspace = CreateKeyspace();
        var key = keyspace.CreateKey("a");
        CoordinationKey[] keys = [key];

        var (read, results) = await watches.TryReadManyAsync(
            keyspace,
            keys,
            TestContext.Current.CancellationToken
        );

        Assert.False(read);
        Assert.Empty(results);
        var entries = logger.Collector.GetSnapshot();
        var entry = Assert.Single(entries);
        Assert.Equal(EventIds.WatchRecordReadFailed, entry.Id.Id);
        Assert.Equal(LogLevel.Warning, entry.Level);
    }

    [Fact]
    public async Task TryReadManyAsync_WhenALaterCallFails_KeepsTheEarlierCallsResults()
    {
        var reader = new FailingRecordReader();
        var logger = new FakeLogger<RespRecordWatchService>();
        var watches = CreateWatches(reader, logger);
        var keyspace = CreateKeyspace();
        const int count = 65;
        var keys = new List<CoordinationKey>(count);
        for (var index = 0; index < count; index++)
        {
            keys.Add(keyspace.CreateKey("k", index));
        }

        var (read, results) = await watches.TryReadManyAsync(
            keyspace,
            keys,
            TestContext.Current.CancellationToken
        );

        Assert.False(read);
        Assert.Equal(RespRecordService.MaxReadKeys, results.Count);
        var entries = logger.Collector.GetSnapshot();
        var entry = Assert.Single(entries);
        Assert.Equal(EventIds.WatchRecordReadFailed, entry.Id.Id);
        Assert.Equal(LogLevel.Warning, entry.Level);
    }

    #endregion

    #region ReadChangesAsync Tests

    [Fact]
    public async Task ReadChangesAsync_WhenAResyncEndsABatch_DeliversItAfterTheBatchsChanges()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var keyspace = CreateKeyspace();
        var a = keyspace.CreateKey("a");
        var b = keyspace.CreateKey("b");
        var c = keyspace.CreateKey("c");
        var nameA = RespKeys.Name(a);
        var nameB = RespKeys.Name(b);
        var nameC = RespKeys.Name(c);
        var value = "v"u8.ToArray();
        var revision8 = new Revision(8);
        var revision9 = new Revision(9);
        var revision12 = new Revision(12);
        var recordA = new StoredRecord(a, value, revision8);
        var recordB = new StoredRecord(b, value, revision9);
        var found = new Dictionary<CoordinationKey, StoredRecord> { [a] = recordA, [b] = recordB };
        var reader = new CannedRecordReader(found);
        var logger = NullLogger<RespRecordWatchService>.Instance;
        var watches = CreateWatches(reader, logger);
        var (channelReader, signals) = CreateChannelReader(7, 12);
        var stream = watches.ReadChangesAsync(
            channelReader,
            keyspace,
            _ => true,
            cancellationToken
        );
        await using var enumerator = stream.GetAsyncEnumerator(cancellationToken);
        var start = await NextAsync(enumerator, cancellationToken);
        Assert.Equal(RecordChangeKind.Resync, start.Kind);
        await WriteAsync(signals, $"8\nw{nameA}", cancellationToken);
        await WriteAsync(signals, $"9\nw{nameB}", cancellationToken);
        await WriteAsync(signals, $"12\nw{nameC}", cancellationToken);

        var first = await NextAsync(enumerator, cancellationToken);
        var second = await NextAsync(enumerator, cancellationToken);
        var third = await NextAsync(enumerator, cancellationToken);

        Assert.Equal(RecordChangeKind.Written, first.Kind);
        Assert.Equal(a, first.Key);
        Assert.Equal(revision8, first.Revision);
        Assert.Equal(RecordChangeKind.Written, second.Kind);
        Assert.Equal(b, second.Key);
        Assert.Equal(revision9, second.Revision);
        Assert.Equal(RecordChangeKind.Resync, third.Kind);
        Assert.Equal(revision12, third.Revision);
        var call = Assert.Single(reader.Calls);
        Assert.Equal<CoordinationKey>([a, b], call);
    }

    [Fact]
    public async Task ReadChangesAsync_WhenAKeyIsDeletedBetweenTwoWrites_DeliversTheDeleteAndTheLastWrite()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var keyspace = CreateKeyspace();
        var a = keyspace.CreateKey("a");
        var nameA = RespKeys.Name(a);
        var value = "v"u8.ToArray();
        var revision9 = new Revision(9);
        var revision10 = new Revision(10);
        var recordA = new StoredRecord(a, value, revision10);
        var found = new Dictionary<CoordinationKey, StoredRecord> { [a] = recordA };
        var reader = new CannedRecordReader(found);
        var logger = NullLogger<RespRecordWatchService>.Instance;
        var watches = CreateWatches(reader, logger);
        var (channelReader, signals) = CreateChannelReader(7);
        var stream = watches.ReadChangesAsync(
            channelReader,
            keyspace,
            _ => true,
            cancellationToken
        );
        await using var enumerator = stream.GetAsyncEnumerator(cancellationToken);
        var start = await NextAsync(enumerator, cancellationToken);
        Assert.Equal(RecordChangeKind.Resync, start.Kind);
        await WriteAsync(signals, $"8\nw{nameA}", cancellationToken);
        await WriteAsync(signals, $"9\nd{nameA}", cancellationToken);
        await WriteAsync(signals, $"10\nw{nameA}", cancellationToken);

        var first = await NextAsync(enumerator, cancellationToken);
        var second = await NextAsync(enumerator, cancellationToken);

        Assert.Equal(RecordChangeKind.Deleted, first.Kind);
        Assert.Equal(a, first.Key);
        Assert.Equal(revision9, first.Revision);
        Assert.Equal(RecordChangeKind.Written, second.Kind);
        Assert.Equal(a, second.Key);
        Assert.Equal(revision10, second.Revision);
        var call = Assert.Single(reader.Calls);
        Assert.Equal<CoordinationKey>([a], call);
    }

    [Fact]
    public async Task ReadChangesAsync_WhenAMessageMakesTheBatchWrite64Keys_EndsTheBatchThere()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var keyspace = CreateKeyspace();
        var value = "v"u8.ToArray();
        const int count = RespRecordService.MaxReadKeys + 1;
        var keys = new List<CoordinationKey>(count);
        var revisions = new List<Revision>(count);
        var found = new Dictionary<CoordinationKey, StoredRecord>();
        var texts = new List<string>(count);
        for (var index = 0; index < count; index++)
        {
            var key = keyspace.CreateKey("k", index);
            var name = RespKeys.Name(key);
            var number = 8 + index;
            var revision = new Revision(number);
            var text = $"{number}\nw{name}";
            keys.Add(key);
            revisions.Add(revision);
            found[key] = new StoredRecord(key, value, revision);
            texts.Add(text);
        }

        var reader = new CannedRecordReader(found);
        var logger = NullLogger<RespRecordWatchService>.Instance;
        var watches = CreateWatches(reader, logger);
        var (channelReader, signals) = CreateChannelReader(7);
        var stream = watches.ReadChangesAsync(
            channelReader,
            keyspace,
            _ => true,
            cancellationToken
        );
        await using var enumerator = stream.GetAsyncEnumerator(cancellationToken);
        var start = await NextAsync(enumerator, cancellationToken);
        Assert.Equal(RecordChangeKind.Resync, start.Kind);
        foreach (var text in texts)
        {
            await WriteAsync(signals, text, cancellationToken);
        }

        var first = await NextAsync(enumerator, cancellationToken);

        Assert.Equal(RecordChangeKind.Written, first.Kind);
        Assert.Equal(keys[0], first.Key);
        Assert.Equal(revisions[0], first.Revision);
        Assert.Single(reader.Calls);
        for (var index = 1; index < count; index++)
        {
            var change = await NextAsync(enumerator, cancellationToken);

            Assert.Equal(RecordChangeKind.Written, change.Kind);
            Assert.Equal(keys[index], change.Key);
            Assert.Equal(revisions[index], change.Revision);
        }

        Assert.Equal(2, reader.Calls.Count);
        var firstCall = reader.Calls[0];
        var secondCall = reader.Calls[1];
        Assert.Equal(RespRecordService.MaxReadKeys, firstCall.Count);
        Assert.Equal(keys[RespRecordService.MaxReadKeys - 1], firstCall[^1]);
        var onlyKey = Assert.Single(secondCall);
        Assert.Equal(keys[RespRecordService.MaxReadKeys], onlyKey);
    }

    [Fact]
    public async Task ReadChangesAsync_WhenTheBatchReadFails_DeliversNothingAndResyncs()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var keyspace = CreateKeyspace();
        var a = keyspace.CreateKey("a");
        var nameA = RespKeys.Name(a);
        var revision12 = new Revision(12);
        var (channelReader, signals) = CreateChannelReader(7, 12, 12);
        var reader = new FailingCheckedRecordReader(signals);
        var logger = new FakeLogger<RespRecordWatchService>();
        var watches = CreateWatches(reader, logger);
        var stream = watches.ReadChangesAsync(
            channelReader,
            keyspace,
            _ => true,
            cancellationToken
        );
        await using var enumerator = stream.GetAsyncEnumerator(cancellationToken);
        var start = await NextAsync(enumerator, cancellationToken);
        Assert.Equal(RecordChangeKind.Resync, start.Kind);
        await WriteAsync(signals, $"8\nw{nameA}", cancellationToken);

        var change = await NextAsync(enumerator, cancellationToken);

        Assert.Equal(RecordChangeKind.Resync, change.Kind);
        Assert.Equal(revision12, change.Revision);
        var entries = logger.Collector.GetSnapshot();
        var entry = Assert.Single(entries);
        Assert.Equal(EventIds.WatchRecordReadFailed, entry.Id.Id);
        Assert.Equal(LogLevel.Warning, entry.Level);
    }

    [Fact]
    public async Task ReadChangesAsync_WhenMoreMessagesAreQueuedThanABatchTakes_EndsTheBatchAt1024()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var keyspace = CreateKeyspace();
        var a = keyspace.CreateKey("a");
        var b = keyspace.CreateKey("b");
        var nameA = RespKeys.Name(a);
        var nameB = RespKeys.Name(b);
        var value = "v"u8.ToArray();
        const int lastANumber = 7 + RespWatchBatch.MaxMessages;
        const int bNumber = lastANumber + 1;
        var revisionA = new Revision(lastANumber);
        var revisionB = new Revision(bNumber);
        var recordA = new StoredRecord(a, value, revisionA);
        var recordB = new StoredRecord(b, value, revisionB);
        var found = new Dictionary<CoordinationKey, StoredRecord> { [a] = recordA, [b] = recordB };
        var reader = new CannedRecordReader(found);
        var logger = NullLogger<RespRecordWatchService>.Instance;
        var watches = CreateWatches(reader, logger);
        var (channelReader, signals) = CreateChannelReader(7);
        var stream = watches.ReadChangesAsync(
            channelReader,
            keyspace,
            _ => true,
            cancellationToken
        );
        await using var enumerator = stream.GetAsyncEnumerator(cancellationToken);
        var start = await NextAsync(enumerator, cancellationToken);
        Assert.Equal(RecordChangeKind.Resync, start.Kind);
        for (var number = 8; number <= lastANumber; number++)
        {
            await WriteAsync(signals, $"{number}\nw{nameA}", cancellationToken);
        }

        await WriteAsync(signals, $"{bNumber}\nw{nameB}", cancellationToken);

        var first = await NextAsync(enumerator, cancellationToken);
        var second = await NextAsync(enumerator, cancellationToken);

        Assert.Equal(RecordChangeKind.Written, first.Kind);
        Assert.Equal(a, first.Key);
        Assert.Equal(revisionA, first.Revision);
        Assert.Equal(RecordChangeKind.Written, second.Kind);
        Assert.Equal(b, second.Key);
        Assert.Equal(revisionB, second.Revision);
        Assert.Equal(2, reader.Calls.Count);
        Assert.Equal<CoordinationKey>([a], reader.Calls[0]);
        Assert.Equal<CoordinationKey>([b], reader.Calls[1]);
    }

    #endregion
}
