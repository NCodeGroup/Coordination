// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using NCode.Coordination.Resp.Logging;
using NCode.Coordination.Resp.Server;
using NCode.Coordination.Resp.Tests.Servers;
using StackExchange.Redis;

namespace NCode.Coordination.Resp.Records.Tests;

public sealed class RespRecordWatchServiceTests(RespServers servers)
{
    /// <summary>
    /// A record service that writes a record again before each of its first reads, so that a watch which reads the record
    /// finds it at a later revision than the one that woke the watch.
    /// </summary>
    /// <param name="inner">The record service that every member delegates to.</param>
    /// <param name="lifetime">The lifetime that each rewrite gives the record.</param>
    /// <param name="rewrites">How many reads write the record again first.</param>
    private sealed class RewritingRecordService(
        IRecordService inner,
        RecordLifetime lifetime,
        int rewrites
    ) : IRecordService
    {
        /// <summary>
        /// The number of reads that have begun.
        /// </summary>
        private int _reads;

        /// <summary>
        /// Gets the record service that every member delegates to.
        /// </summary>
        private IRecordService Inner { get; } = inner;

        /// <summary>
        /// Gets the lifetime that each rewrite gives the record.
        /// </summary>
        private RecordLifetime Lifetime { get; } = lifetime;

        /// <summary>
        /// Gets how many reads write the record again first.
        /// </summary>
        private int Rewrites { get; } = rewrites;

        /// <inheritdoc />
        public ValueTask<RecordWriteResult> CreateAsync(
            CoordinationKey key,
            ReadOnlyMemory<byte> value,
            RecordLifetime lifetime,
            OperationOptions? options,
            CancellationToken cancellationToken
        ) => Inner.CreateAsync(key, value, lifetime, options, cancellationToken);

        /// <inheritdoc />
        public async ValueTask<StoredRecord?> ReadAsync(
            CoordinationKey key,
            OperationOptions? options,
            CancellationToken cancellationToken
        )
        {
            var number = Interlocked.Increment(ref _reads);
            if (number <= Rewrites)
            {
                var current = await Inner.ReadAsync(key, options, cancellationToken);
                if (current is not null)
                {
                    var text = string.Create(CultureInfo.InvariantCulture, $"rewrite-{number}");
                    var value = Encoding.UTF8.GetBytes(text);
                    await Inner.CompareAndSwapAsync(
                        key,
                        current.Revision,
                        value,
                        Lifetime,
                        options,
                        cancellationToken
                    );
                }
            }

            return await Inner.ReadAsync(key, options, cancellationToken);
        }

        /// <inheritdoc />
        public ValueTask<RecordWriteResult> CompareAndSwapAsync(
            CoordinationKey key,
            Revision expected,
            ReadOnlyMemory<byte> value,
            RecordLifetime lifetime,
            OperationOptions? options,
            CancellationToken cancellationToken
        ) => Inner.CompareAndSwapAsync(key, expected, value, lifetime, options, cancellationToken);

        /// <inheritdoc />
        public ValueTask<RecordDeleteStatus> CompareAndDeleteAsync(
            CoordinationKey key,
            Revision expected,
            OperationOptions? options,
            CancellationToken cancellationToken
        ) => Inner.CompareAndDeleteAsync(key, expected, options, cancellationToken);

        /// <inheritdoc />
        public ValueTask<StoredRecord?> TakeAsync(
            CoordinationKey key,
            OperationOptions? options,
            CancellationToken cancellationToken
        ) => Inner.TakeAsync(key, options, cancellationToken);

        /// <inheritdoc />
        public ValueTask<RecordPage> ListAsync(
            CoordinationKey prefix,
            RecordPageRequest page,
            OperationOptions? options,
            CancellationToken cancellationToken
        ) => Inner.ListAsync(prefix, page, options, cancellationToken);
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
        Func<IRecordService, IRecordService>? decorate = null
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
        var watched = decorate is null ? records : decorate(records);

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
            inner => new RewritingRecordService(inner, lifetime, rewrites)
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

    #region TryReadAsync Tests

    [Fact]
    public async Task TryReadAsync_WhenTheServerIsUnreachable_LogsTheReadFailureOnce()
    {
        var connection = new RespConnection(
            _ =>
                ValueTask.FromException<IConnectionMultiplexer>(
                    new RedisConnectionException(
                        ConnectionFailureType.UnableToConnect,
                        CommandFlags.None,
                        "unreachable",
                        null,
                        CommandStatus.Unknown
                    )
                ),
            owned: false
        );
        var profile = RespProfiles.Valkey;
        var table = new RespRecordTable(new RespServer(connection), profile);
        var schedule = new RespCheckSchedule(TimeSpan.FromMinutes(1), TimeProvider.System);
        var subscriptions = new RespSubscriptions(
            connection,
            profile,
            schedule,
            NullLoggerFactory.Instance
        );
        var records = new RespRecordService(table);
        var logger = new FakeLogger<RespRecordWatchService>();
        var watches = new RespRecordWatchService(table, records, subscriptions, logger);
        var key = CreateKeyspace().CreateKey("a");

        var (read, record) = await watches.TryReadAsync(key, TestContext.Current.CancellationToken);

        Assert.False(read);
        Assert.Null(record);
        var entries = logger.Collector.GetSnapshot();
        var entry = Assert.Single(entries);
        Assert.Equal(EventIds.WatchRecordReadFailed, entry.Id.Id);
        Assert.Equal(LogLevel.Warning, entry.Level);
    }

    #endregion
}
