// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using Moq;
using NCode.Coordination.Resp.Keys;
using NCode.Coordination.Resp.Server;
using NCode.Coordination.Resp.Tests.Servers;
using StackExchange.Redis;

namespace NCode.Coordination.Resp.Records.Tests;

public sealed class RespRecordServiceTests(RespServers servers) : IDisposable
{
    // Long enough that a loaded machine writes every record before the first one expires: each script that writes a
    // record first deletes the records whose deadline has passed, so a record that expires early is never counted.
    private const int ExpiringLifetimeMilliseconds = 5_000;

    private static RespServer CreateUnreachableServer()
    {
        var failure = new InvalidOperationException("The test reaches no server.");
        var connection = new RespConnection(
            _ => ValueTask.FromException<IConnectionMultiplexer>(failure),
            owned: false
        );

        return new RespServer(connection);
    }

    private static RespRecordService CreateService(RespServer server)
    {
        var table = new RespRecordTable(server, RespProfiles.Garnet);

        return new RespRecordService(table);
    }

    private static async Task<ConnectionMultiplexer> ConnectAsync(
        string endpoint,
        CancellationToken cancellationToken
    )
    {
        var connecting = ConnectionMultiplexer.ConnectAsync(endpoint);

        return await connecting.WaitAsync(cancellationToken);
    }

    private static RespRecordService CreateService(
        IConnectionMultiplexer multiplexer,
        RespProfile profile
    )
    {
        var connection = new RespConnection(_ => ValueTask.FromResult(multiplexer), owned: false);

        var server = new RespServer(connection);
        var table = new RespRecordTable(server, profile);

        return new RespRecordService(table);
    }

    private static Keyspace CreateKeyspace()
    {
        var id = Guid.NewGuid();
        var segment = KeySegment.FromGuid(id);

        return new Keyspace("resp-tests", segment);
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

    private static RecordLifetime ForMilliseconds(int milliseconds)
    {
        var duration = TimeSpan.FromMilliseconds(milliseconds);
        var timeToLive = new TimeToLive(duration);

        return RecordLifetime.ForTimeToLive(timeToLive);
    }

    private static async Task WaitUntilExpiredAsync(
        IConnectionMultiplexer multiplexer,
        Keyspace keyspace,
        CancellationToken cancellationToken
    )
    {
        var database = multiplexer.GetDatabase();
        var servers = multiplexer.GetServers();
        var server = servers[0];
        var deadlinesKey = RespRecordTable.Keys(keyspace)[3];
        var latest = await database.SortedSetRangeByRankWithScoresAsync(deadlinesKey, -1, -1);
        var deadline = Assert.Single(latest).Score;
        var timeout = TimeSpan.FromSeconds(15);

        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            var time = await server.TimeAsync();
            var now = (time - DateTime.UnixEpoch).TotalMilliseconds;
            if (now >= deadline)
            {
                return;
            }

            Assert.True(
                elapsed.Elapsed < timeout,
                "The deadlines did not pass on the server's clock."
            );
            await Task.Delay(50, cancellationToken);
        }
    }

    private static async Task AssertCreatePublishesTheWriteAsync(
        string endpoint,
        RespProfile profile
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var multiplexer = await ConnectAsync(endpoint, cancellationToken);
        var service = CreateService(multiplexer, profile);
        var keyspace = CreateKeyspace();
        var key = keyspace.CreateKey("cfg", 7);
        var value = "v"u8.ToArray();
        var channel = WatchChannel(keyspace, profile);
        var subscriber = multiplexer.GetSubscriber();
        var queue = await subscriber.SubscribeAsync(channel);

        var result = await service.CreateAsync(
            key,
            value,
            RecordLifetime.Persistent,
            null,
            cancellationToken
        );
        var message = await ReadMessageAsync(queue, cancellationToken);
        await queue.UnsubscribeAsync();

        var name = RespKeys.Name(key);
        Assert.True(result.IsWritten);
        Assert.Equal($"{result.Revision.Value}\nw{name}", message);
    }

    private static async Task AssertReadDeletesAnExpiredRecordAsync(
        string endpoint,
        RespProfile profile
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var multiplexer = await ConnectAsync(endpoint, cancellationToken);
        var service = CreateService(multiplexer, profile);
        var keyspace = CreateKeyspace();
        var a = keyspace.CreateKey("a");
        var b = keyspace.CreateKey("b");
        var value = "v"u8.ToArray();
        var lifetime = ForMilliseconds(200);
        var created = await service.CreateAsync(a, value, lifetime, null, cancellationToken);
        Assert.True(created.IsWritten);
        var channel = WatchChannel(keyspace, profile);
        var subscriber = multiplexer.GetSubscriber();
        var queue = await subscriber.SubscribeAsync(channel);

        await WaitUntilExpiredAsync(multiplexer, keyspace, cancellationToken);
        var read = await service.ReadAsync(b, null, cancellationToken);
        var message = await ReadMessageAsync(queue, cancellationToken);
        await queue.UnsubscribeAsync();
        var recordsKey = RespRecordTable.Keys(keyspace)[1];
        var database = multiplexer.GetDatabase();
        var exists = await database.KeyExistsAsync(recordsKey);

        var name = RespKeys.Name(a);
        Assert.Null(read);
        Assert.Equal($"{created.Revision.Value + 1}\nd{name}", message);
        Assert.False(exists);
    }

    private static async Task AssertReadManyReturnsEachRecordOrNullInOrderAsync(
        string endpoint,
        RespProfile profile
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var multiplexer = await ConnectAsync(endpoint, cancellationToken);
        var service = CreateService(multiplexer, profile);
        var keyspace = CreateKeyspace();
        var a = keyspace.CreateKey("a");
        var b = keyspace.CreateKey("b");
        var c = keyspace.CreateKey("c");
        var valueA = "a"u8.ToArray();
        var valueC = "c"u8.ToArray();
        var createdA = await service.CreateAsync(
            a,
            valueA,
            RecordLifetime.Persistent,
            null,
            cancellationToken
        );
        var createdC = await service.CreateAsync(
            c,
            valueC,
            RecordLifetime.Persistent,
            null,
            cancellationToken
        );
        Assert.True(createdA.IsWritten);
        Assert.True(createdC.IsWritten);

        var records = await service.ReadManyAsync(keyspace, [a, b, c], cancellationToken);

        Assert.Equal(3, records.Count);
        var first = Assert.IsType<StoredRecord>(records[0]);
        var actualA = first.Value.ToArray();
        Assert.Equal(a, first.Key);
        Assert.Equal(valueA, actualA);
        Assert.Equal(createdA.Revision, first.Revision);
        Assert.Null(records[1]);
        var third = Assert.IsType<StoredRecord>(records[2]);
        var actualC = third.Value.ToArray();
        Assert.Equal(c, third.Key);
        Assert.Equal(valueC, actualC);
        Assert.Equal(createdC.Revision, third.Revision);
    }

    private static async Task AssertCreateKeepsTheTableAnHourPastTheLastDeadlineAsync(
        string endpoint,
        RespProfile profile
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var multiplexer = await ConnectAsync(endpoint, cancellationToken);
        var service = CreateService(multiplexer, profile);
        var keyspace = CreateKeyspace();
        var database = multiplexer.GetDatabase();
        var recordsKey = RespRecordTable.Keys(keyspace)[1];
        var a = keyspace.CreateKey("a");
        var b = keyspace.CreateKey("b");
        var value = "v"u8.ToArray();
        var deadline = ForMilliseconds(30_000);

        await service.CreateAsync(a, value, deadline, null, cancellationToken);
        var withDeadline = await database.KeyTimeToLiveAsync(recordsKey);
        await service.CreateAsync(b, value, RecordLifetime.Persistent, null, cancellationToken);
        var withPersistent = await database.KeyTimeToLiveAsync(recordsKey);

        var minimum = TimeSpan.FromMinutes(60);
        var maximum = TimeSpan.FromMinutes(61);
        Assert.NotNull(withDeadline);
        Assert.InRange(withDeadline.Value, minimum, maximum);
        Assert.Null(withPersistent);
    }

    private static async Task AssertListPagesThroughKeysOfTheLongestSegmentsAsync(
        string endpoint,
        RespProfile profile
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var multiplexer = await ConnectAsync(endpoint, cancellationToken);
        var service = CreateService(multiplexer, profile);
        var keyspace = CreateKeyspace();
        var text = new string('\u00e9', 256);
        var segment = KeySegment.FromString(text);
        var texts = Enumerable.Range(0, 15).Select(_ => segment).ToList();
        var keys = Enumerable
            .Range(0, 3)
            .Select(number =>
            {
                var last = KeySegment.FromInt64(number);

                return keyspace.CreateKey([.. texts, last]);
            })
            .ToList();
        var value = "v"u8.ToArray();
        foreach (var key in keys)
        {
            var result = await service.CreateAsync(
                key,
                value,
                RecordLifetime.Persistent,
                null,
                cancellationToken
            );
            Assert.True(result.IsWritten);
        }
        var prefix = keyspace.CreateKey(texts[0]);

        var seen = new List<CoordinationKey>();
        string? token = null;
        var pages = 0;
        do
        {
            var request = new RecordPageRequest(1) { ContinuationToken = token };
            var page = await service.ListAsync(prefix, request, null, cancellationToken);
            var pageKeys = page.Records.Select(record => record.Key);
            seen.AddRange(pageKeys);
            token = page.ContinuationToken;
            pages++;
        } while (token is not null && pages < 10);

        var distinctCount = seen.Distinct().Count();
        Assert.Null(token);
        Assert.Equal(3, seen.Count);
        Assert.Equal(keys.Count, distinctCount);
        Assert.All(keys, key => Assert.Contains(key, seen));
    }

    private static async Task AssertListStopsAfterItsBudgetAsync(
        string endpoint,
        RespProfile profile
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var multiplexer = await ConnectAsync(endpoint, cancellationToken);
        var service = CreateService(multiplexer, profile);
        var keyspace = CreateKeyspace();
        var value = "v"u8.ToArray();
        var lifetime = ForMilliseconds(ExpiringLifetimeMilliseconds);
        const int count = 200;
        var creates = new List<Task<RecordWriteResult>>(count);
        for (var index = 0; index < count; index++)
        {
            var key = keyspace.CreateKey("e", index);
            var creating = service.CreateAsync(key, value, lifetime, null, cancellationToken);
            var task = creating.AsTask();
            creates.Add(task);
        }
        var results = await Task.WhenAll(creates);
        Assert.All(results, result => Assert.True(result.IsWritten));
        var database = multiplexer.GetDatabase();
        var deadlinesKey = RespRecordTable.Keys(keyspace)[3];
        var pending = await database.SortedSetLengthAsync(deadlinesKey);
        Assert.Equal(count, pending);

        await WaitUntilExpiredAsync(multiplexer, keyspace, cancellationToken);
        var prefix = keyspace.CreateKey("e");
        var request = new RecordPageRequest(1);
        var page = await service.ListAsync(prefix, request, null, cancellationToken);

        Assert.Empty(page.Records);
        Assert.NotNull(page.ContinuationToken);
    }

    private static async Task AssertListPagesPastExpiredMembersToTheRecordAsync(
        string endpoint,
        RespProfile profile
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var multiplexer = await ConnectAsync(endpoint, cancellationToken);
        var service = CreateService(multiplexer, profile);
        var keyspace = CreateKeyspace();
        var value = "v"u8.ToArray();
        var lifetime = ForMilliseconds(ExpiringLifetimeMilliseconds);
        const int count = 200;
        var creates = new List<Task<RecordWriteResult>>(count);
        for (var index = 0; index < count; index++)
        {
            var key = keyspace.CreateKey("e", index);
            var creating = service.CreateAsync(key, value, lifetime, null, cancellationToken);
            var task = creating.AsTask();
            creates.Add(task);
        }
        var results = await Task.WhenAll(creates);
        Assert.All(results, result => Assert.True(result.IsWritten));
        var liveKey = keyspace.CreateKey("e", "live");
        var live = await service.CreateAsync(
            liveKey,
            value,
            RecordLifetime.Persistent,
            null,
            cancellationToken
        );
        Assert.True(live.IsWritten);
        var database = multiplexer.GetDatabase();
        var deadlinesKey = RespRecordTable.Keys(keyspace)[3];
        var pending = await database.SortedSetLengthAsync(deadlinesKey);
        Assert.Equal(count, pending);

        await WaitUntilExpiredAsync(multiplexer, keyspace, cancellationToken);
        var prefix = keyspace.CreateKey("e");
        var seen = new List<CoordinationKey>();
        string? token = null;
        var pages = 0;
        do
        {
            var request = new RecordPageRequest(1) { ContinuationToken = token };
            var page = await service.ListAsync(prefix, request, null, cancellationToken);
            Assert.True(page.Records.Length <= 1);
            var pageKeys = page.Records.Select(record => record.Key);
            seen.AddRange(pageKeys);
            token = page.ContinuationToken;
            pages++;
        } while (token is not null && pages <= 20);

        Assert.Null(token);
        var single = Assert.Single(seen);
        Assert.Equal(liveKey, single);
    }

    private static async Task AssertReadDeletesAtMost64ExpiredRecordsAsync(
        string endpoint,
        RespProfile profile
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var multiplexer = await ConnectAsync(endpoint, cancellationToken);
        var service = CreateService(multiplexer, profile);
        var keyspace = CreateKeyspace();
        var value = "v"u8.ToArray();
        var lifetime = ForMilliseconds(ExpiringLifetimeMilliseconds);
        for (var index = 0; index < 65; index++)
        {
            var key = keyspace.CreateKey("e", index);
            var result = await service.CreateAsync(key, value, lifetime, null, cancellationToken);
            Assert.True(result.IsWritten);
        }
        var database = multiplexer.GetDatabase();
        var deadlinesKey = RespRecordTable.Keys(keyspace)[3];
        var pending = await database.SortedSetLengthAsync(deadlinesKey);
        Assert.Equal(65, pending);
        var channel = WatchChannel(keyspace, profile);
        var subscriber = multiplexer.GetSubscriber();
        var queue = await subscriber.SubscribeAsync(channel);

        await WaitUntilExpiredAsync(multiplexer, keyspace, cancellationToken);
        var other = keyspace.CreateKey("other");
        await service.ReadAsync(other, null, cancellationToken);
        var first = await ReadMessageAsync(queue, cancellationToken);
        await service.ReadAsync(other, null, cancellationToken);
        var second = await ReadMessageAsync(queue, cancellationToken);
        await queue.UnsubscribeAsync();

        var firstLines = first.Split('\n');
        var secondLines = second.Split('\n');
        Assert.Equal(65, firstLines.Length);
        Assert.Equal(2, secondLines.Length);
    }

    private MockRepository Mocks { get; } = new(MockBehavior.Strict);

    public void Dispose() => Mocks.Verify();

    private (RespServer Server, Mock<IDatabase> Database) CreateServer()
    {
        var database = Mocks.Create<IDatabase>();
        var multiplexer = Mocks.Create<IConnectionMultiplexer>();
        multiplexer
            .Setup(x => x.GetDatabase(It.IsAny<int>(), It.IsAny<object?>()))
            .Returns(database.Object)
            .Verifiable();
        var connection = new RespConnection(
            _ => ValueTask.FromResult(multiplexer.Object),
            owned: false
        );

        return (new RespServer(connection), database);
    }

    #region CreateAsync Tests

    [RespServerFact]
    public Task CreateAsync_Valkey_PublishesTheWriteOnTheWatchChannel() =>
        AssertCreatePublishesTheWriteAsync(servers.Valkey, RespProfiles.Valkey);

    [RespServerFact]
    public Task CreateAsync_Garnet_PublishesTheWriteOnTheWatchChannel() =>
        AssertCreatePublishesTheWriteAsync(servers.Garnet, RespProfiles.Garnet);

    [RespServerFact]
    public Task CreateAsync_Valkey_KeepsTheTableAnHourPastTheLastDeadline() =>
        AssertCreateKeepsTheTableAnHourPastTheLastDeadlineAsync(
            servers.Valkey,
            RespProfiles.Valkey
        );

    [RespServerFact]
    public Task CreateAsync_Garnet_KeepsTheTableAnHourPastTheLastDeadline() =>
        AssertCreateKeepsTheTableAnHourPastTheLastDeadlineAsync(
            servers.Garnet,
            RespProfiles.Garnet
        );

    #endregion

    #region ReadAsync Tests

    [RespServerFact]
    public Task ReadAsync_Valkey_DeletesAnExpiredRecordAndPublishesTheDelete() =>
        AssertReadDeletesAnExpiredRecordAsync(servers.Valkey, RespProfiles.Valkey);

    [RespServerFact]
    public Task ReadAsync_Garnet_DeletesAnExpiredRecordAndPublishesTheDelete() =>
        AssertReadDeletesAnExpiredRecordAsync(servers.Garnet, RespProfiles.Garnet);

    [RespServerFact]
    public Task ReadAsync_Valkey_DeletesAtMost64ExpiredRecordsAtOnce() =>
        AssertReadDeletesAtMost64ExpiredRecordsAsync(servers.Valkey, RespProfiles.Valkey);

    [RespServerFact]
    public Task ReadAsync_Garnet_DeletesAtMost64ExpiredRecordsAtOnce() =>
        AssertReadDeletesAtMost64ExpiredRecordsAsync(servers.Garnet, RespProfiles.Garnet);

    #endregion

    #region ReadManyAsync Tests

    [RespServerFact]
    public Task ReadManyAsync_Valkey_ReturnsEachRecordOrNullInOrder() =>
        AssertReadManyReturnsEachRecordOrNullInOrderAsync(servers.Valkey, RespProfiles.Valkey);

    [RespServerFact]
    public Task ReadManyAsync_Garnet_ReturnsEachRecordOrNullInOrder() =>
        AssertReadManyReturnsEachRecordOrNullInOrderAsync(servers.Garnet, RespProfiles.Garnet);

    [Fact]
    public async Task ReadManyAsync_WhenThereAreNoKeys_ReturnsEmptyWithoutACall()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var keyspace = new Keyspace("prod");
        var server = CreateUnreachableServer();
        var service = CreateService(server);

        var records = await service.ReadManyAsync(keyspace, [], cancellationToken);

        Assert.Empty(records);
    }

    [Fact]
    public async Task ReadManyAsync_WhenThereAreMoreThan64Keys_ThrowsArgumentOutOfRangeException()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var keyspace = new Keyspace("prod");
        var server = CreateUnreachableServer();
        var service = CreateService(server);
        var keys = Enumerable
            .Range(0, RespRecordService.MaxReadKeys + 1)
            .Select(index => keyspace.CreateKey("k", index))
            .ToArray();

        var exception = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await service.ReadManyAsync(keyspace, keys, cancellationToken)
        );

        Assert.Equal("keys", exception.ParamName);
    }

    [Fact]
    public async Task ReadManyAsync_WhenAKeyIsInAnotherKeyspace_ThrowsArgumentException()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var keyspace = new Keyspace("prod");
        var other = new Keyspace("other");
        var server = CreateUnreachableServer();
        var service = CreateService(server);
        CoordinationKey[] keys = [keyspace.CreateKey("a"), other.CreateKey("b")];

        var exception = await Assert.ThrowsAsync<ArgumentException>(async () =>
            await service.ReadManyAsync(keyspace, keys, cancellationToken)
        );

        Assert.Equal("keys", exception.ParamName);
    }

    [Fact]
    public async Task ReadManyAsync_WhenAKeyIsNull_ThrowsArgumentException()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var keyspace = new Keyspace("prod");
        var server = CreateUnreachableServer();
        var service = CreateService(server);
        CoordinationKey?[] keys = [keyspace.CreateKey("a"), null];

        var exception = await Assert.ThrowsAsync<ArgumentException>(async () =>
            await service.ReadManyAsync(keyspace, keys!, cancellationToken)
        );

        Assert.Equal("keys", exception.ParamName);
    }

    [Fact]
    public async Task ReadManyAsync_WhenTheReplyHasTheWrongNumberOfFields_ThrowsCoordinationException()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (server, database) = CreateServer();
        var keyspace = new Keyspace("prod");
        var status = RedisResult.Create((RedisValue)0, ResultType.Integer);
        var revision = RedisResult.Create((RedisValue)"5");
        var value = RedisResult.Create((RedisValue)"v");
        var reply = RedisResult.Create([status, revision, value]);
        database
            .Setup(x =>
                x.ScriptEvaluateAsync(
                    It.IsAny<string>(),
                    It.IsAny<RedisKey[]?>(),
                    It.IsAny<RedisValue[]?>(),
                    CommandFlags.None
                )
            )
            .ReturnsAsync(reply)
            .Verifiable();
        var service = CreateService(server);
        CoordinationKey[] keys = [keyspace.CreateKey("a"), keyspace.CreateKey("b")];

        await Assert.ThrowsAsync<CoordinationException>(async () =>
            await service.ReadManyAsync(keyspace, keys, cancellationToken)
        );
    }

    [Fact]
    public async Task ReadManyAsync_WhenTheReplyStatusIsNotZero_ThrowsCoordinationException()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (server, database) = CreateServer();
        var keyspace = new Keyspace("prod");
        var status = RedisResult.Create((RedisValue)1, ResultType.Integer);
        var revision = RedisResult.Create((RedisValue)"5");
        var value = RedisResult.Create((RedisValue)"v");
        var reply = RedisResult.Create([status, revision, value]);
        database
            .Setup(x =>
                x.ScriptEvaluateAsync(
                    It.IsAny<string>(),
                    It.IsAny<RedisKey[]?>(),
                    It.IsAny<RedisValue[]?>(),
                    CommandFlags.None
                )
            )
            .ReturnsAsync(reply)
            .Verifiable();
        var service = CreateService(server);
        CoordinationKey[] keys = [keyspace.CreateKey("a")];

        await Assert.ThrowsAsync<CoordinationException>(async () =>
            await service.ReadManyAsync(keyspace, keys, cancellationToken)
        );
    }

    [Fact]
    public async Task ReadManyAsync_WhenThereAre64Keys_ReadsThemInOneCall()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (server, database) = CreateServer();
        var keyspace = new Keyspace("prod");
        var status = RedisResult.Create((RedisValue)0, ResultType.Integer);
        var absent = RedisResult.Create((RedisValue)0, ResultType.Integer);
        var empty = RedisResult.Create((RedisValue)"");
        var items = new RedisResult[1 + 2 * RespRecordService.MaxReadKeys];
        items[0] = status;
        for (var index = 0; index < RespRecordService.MaxReadKeys; index++)
        {
            items[1 + 2 * index] = absent;
            items[2 + 2 * index] = empty;
        }

        var reply = RedisResult.Create(items);
        RedisValue[]? values = null;
        database
            .Setup(x =>
                x.ScriptEvaluateAsync(
                    It.IsAny<string>(),
                    It.IsAny<RedisKey[]?>(),
                    It.IsAny<RedisValue[]?>(),
                    CommandFlags.None
                )
            )
            .Callback<string, RedisKey[]?, RedisValue[]?, CommandFlags>(
                (_, _, v, _) =>
                {
                    values = v;
                }
            )
            .ReturnsAsync(reply)
            .Verifiable();
        var service = CreateService(server);
        var keys = Enumerable
            .Range(0, RespRecordService.MaxReadKeys)
            .Select(index => keyspace.CreateKey("k", index))
            .ToArray();

        var records = await service.ReadManyAsync(keyspace, keys, cancellationToken);

        Assert.Equal(RespRecordService.MaxReadKeys, records.Count);
        Assert.All(records, record => Assert.Null(record));
        Assert.NotNull(values);
        Assert.Equal(3 + RespRecordService.MaxReadKeys, values.Length);
    }

    #endregion

    #region CompareAndSwapAsync Tests

    [Fact]
    public async Task CompareAndSwapAsync_ValueLongerThanTheLimit_ThrowsArgumentException()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var keyspace = new Keyspace("prod");
        var server = CreateUnreachableServer();
        var service = CreateService(server);
        var key = keyspace.CreateKey("a");
        var expected = new Revision(1);
        var value = new byte[CoordinationLimits.MaxValueLength + 1];
        var lifetime = RecordLifetime.Persistent;

        var exception = await Assert.ThrowsAsync<ArgumentException>(async () =>
            await service.CompareAndSwapAsync(
                key,
                expected,
                value,
                lifetime,
                null,
                cancellationToken
            )
        );

        Assert.Equal("value", exception.ParamName);
    }

    [Fact]
    public async Task CompareAndSwapAsync_ValueOfTheLimit_WritesIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (server, database) = CreateServer();
        var keyspace = new Keyspace("prod");
        var status = RedisResult.Create((RedisValue)0, ResultType.Integer);
        var revision = RedisResult.Create((RedisValue)"8");
        var reply = RedisResult.Create([status, revision]);
        database
            .Setup(x =>
                x.ScriptEvaluateAsync(
                    It.IsAny<string>(),
                    It.IsAny<RedisKey[]?>(),
                    It.IsAny<RedisValue[]?>(),
                    CommandFlags.None
                )
            )
            .ReturnsAsync(reply)
            .Verifiable();
        var service = CreateService(server);
        var key = keyspace.CreateKey("a");
        var expected = new Revision(1);
        var value = new byte[CoordinationLimits.MaxValueLength];
        var lifetime = RecordLifetime.Persistent;

        var result = await service.CompareAndSwapAsync(
            key,
            expected,
            value,
            lifetime,
            null,
            cancellationToken
        );

        var expectedRevision = new Revision(8);
        Assert.True(result.IsWritten);
        Assert.Equal(expectedRevision, result.Revision);
    }

    #endregion

    #region ListAsync Tests

    [RespServerFact]
    public Task ListAsync_Valkey_PagesThroughKeysOfTheLongestSegments() =>
        AssertListPagesThroughKeysOfTheLongestSegmentsAsync(servers.Valkey, RespProfiles.Valkey);

    [RespServerFact]
    public Task ListAsync_Garnet_PagesThroughKeysOfTheLongestSegments() =>
        AssertListPagesThroughKeysOfTheLongestSegmentsAsync(servers.Garnet, RespProfiles.Garnet);

    [RespServerFact]
    public Task ListAsync_Valkey_ExpiredMembersPastTheBudget_ReturnsAnEmptyPageWithAToken() =>
        AssertListStopsAfterItsBudgetAsync(servers.Valkey, RespProfiles.Valkey);

    [RespServerFact]
    public Task ListAsync_Garnet_ExpiredMembersPastTheBudget_ReturnsAnEmptyPageWithAToken() =>
        AssertListStopsAfterItsBudgetAsync(servers.Garnet, RespProfiles.Garnet);

    [RespServerFact]
    public Task ListAsync_Valkey_ExpiredMembersAndOneRecord_PagesToTheRecord() =>
        AssertListPagesPastExpiredMembersToTheRecordAsync(servers.Valkey, RespProfiles.Valkey);

    [RespServerFact]
    public Task ListAsync_Garnet_ExpiredMembersAndOneRecord_PagesToTheRecord() =>
        AssertListPagesPastExpiredMembersToTheRecordAsync(servers.Garnet, RespProfiles.Garnet);

    [Fact]
    public async Task ListAsync_TokenOfAnotherPrefix_ThrowsArgumentException()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var keyspace = new Keyspace("prod");
        var server = CreateUnreachableServer();
        var service = CreateService(server);
        var prefix = keyspace.CreateKey("a");
        var other = keyspace.CreateKey("b");
        var token = RespKeys.Member(other);
        var page = new RecordPageRequest(10) { ContinuationToken = token };

        var exception = await Assert.ThrowsAsync<ArgumentException>(async () =>
            await service.ListAsync(prefix, page, null, cancellationToken)
        );

        Assert.Equal("page", exception.ParamName);
    }

    [Fact]
    public async Task ListAsync_TokenEqualToThePrefixMember_ThrowsArgumentException()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var keyspace = new Keyspace("prod");
        var server = CreateUnreachableServer();
        var service = CreateService(server);
        var prefix = keyspace.CreateKey("a");
        var token = RespKeys.MemberPrefix(prefix);
        var page = new RecordPageRequest(10) { ContinuationToken = token };

        var exception = await Assert.ThrowsAsync<ArgumentException>(async () =>
            await service.ListAsync(prefix, page, null, cancellationToken)
        );

        Assert.Equal("page", exception.ParamName);
    }

    [Fact]
    public async Task ListAsync_TokenUnderThePrefix_StartsThePageAfterTheToken()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (server, database) = CreateServer();
        var keyspace = new Keyspace("prod");
        var status = RedisResult.Create((RedisValue)0, ResultType.Integer);
        var revision = RedisResult.Create((RedisValue)"7");
        var empty = RedisResult.Create((RedisValue)"");
        var reply = RedisResult.Create([status, revision, empty]);
        RedisValue[]? values = null;
        database
            .Setup(x =>
                x.ScriptEvaluateAsync(
                    It.IsAny<string>(),
                    It.IsAny<RedisKey[]?>(),
                    It.IsAny<RedisValue[]?>(),
                    CommandFlags.None
                )
            )
            .Callback<string, RedisKey[]?, RedisValue[]?, CommandFlags>(
                (_, _, v, _) =>
                {
                    values = v;
                }
            )
            .ReturnsAsync(reply)
            .Verifiable();
        var service = CreateService(server);
        var prefix = keyspace.CreateKey("a");
        var under = keyspace.CreateKey("a", "b");
        var token = RespKeys.Member(under);
        var page = new RecordPageRequest(10) { ContinuationToken = token };

        var result = await service.ListAsync(prefix, page, null, cancellationToken);

        Assert.Empty(result.Records);
        Assert.NotNull(values);
        Assert.Equal("(" + token, (string?)values[3]);
    }

    [Fact]
    public async Task ListAsync_Reply_ReturnsTheRecordsAndTheToken()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (server, database) = CreateServer();
        var keyspace = new Keyspace("prod");
        var status = RedisResult.Create((RedisValue)0, ResultType.Integer);
        var revision = RedisResult.Create((RedisValue)"7");
        var token = RedisResult.Create((RedisValue)"tok");
        var name = RedisResult.Create((RedisValue)"0:ta/tb");
        var recordRevision = RedisResult.Create((RedisValue)"5");
        var recordValue = RedisResult.Create((RedisValue)"v");
        var reply = RedisResult.Create([
            status,
            revision,
            token,
            name,
            recordRevision,
            recordValue,
        ]);
        database
            .Setup(x =>
                x.ScriptEvaluateAsync(
                    It.IsAny<string>(),
                    It.IsAny<RedisKey[]?>(),
                    It.IsAny<RedisValue[]?>(),
                    CommandFlags.None
                )
            )
            .ReturnsAsync(reply)
            .Verifiable();
        var service = CreateService(server);
        var prefix = keyspace.CreateKey("a");
        var request = new RecordPageRequest(10);

        var result = await service.ListAsync(prefix, request, null, cancellationToken);

        var expectedKey = keyspace.CreateKey("a", "b");
        var expectedValue = "v"u8.ToArray();
        var expectedRevision = new Revision(7);
        var expectedRecordRevision = new Revision(5);
        Assert.Equal(expectedRevision, result.Revision);
        var record = Assert.Single(result.Records);
        Assert.Equal(expectedKey, record.Key);
        Assert.Equal(expectedRecordRevision, record.Revision);
        var actualValue = record.Value.ToArray();
        Assert.Equal(expectedValue, actualValue);
        Assert.Equal("tok", result.ContinuationToken);
    }

    [Fact]
    public async Task ListAsync_NameTheProviderDidNotWrite_ThrowsUnavailableWithOutcomeUnknown()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (server, database) = CreateServer();
        var keyspace = new Keyspace("prod");
        var status = RedisResult.Create((RedisValue)0, ResultType.Integer);
        var revision = RedisResult.Create((RedisValue)"7");
        var token = RedisResult.Create((RedisValue)"tok");
        var name = RedisResult.Create((RedisValue)"x:ta");
        var recordRevision = RedisResult.Create((RedisValue)"5");
        var recordValue = RedisResult.Create((RedisValue)"v");
        var reply = RedisResult.Create([
            status,
            revision,
            token,
            name,
            recordRevision,
            recordValue,
        ]);
        database
            .Setup(x =>
                x.ScriptEvaluateAsync(
                    It.IsAny<string>(),
                    It.IsAny<RedisKey[]?>(),
                    It.IsAny<RedisValue[]?>(),
                    CommandFlags.None
                )
            )
            .ReturnsAsync(reply)
            .Verifiable();
        var service = CreateService(server);
        var prefix = keyspace.CreateKey("a");
        var request = new RecordPageRequest(10);

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await service.ListAsync(prefix, request, null, cancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task ListAsync_MoreRecordsThanTheLimit_ThrowsUnavailableWithOutcomeUnknown()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (server, database) = CreateServer();
        var keyspace = new Keyspace("prod");
        var status = RedisResult.Create((RedisValue)0, ResultType.Integer);
        var revision = RedisResult.Create((RedisValue)"7");
        var token = RedisResult.Create((RedisValue)"");
        var firstName = RedisResult.Create((RedisValue)"0:ta");
        var secondName = RedisResult.Create((RedisValue)"0:tb");
        var recordRevision = RedisResult.Create((RedisValue)"5");
        var recordValue = RedisResult.Create((RedisValue)"v");
        var reply = RedisResult.Create([
            status,
            revision,
            token,
            firstName,
            recordRevision,
            recordValue,
            secondName,
            recordRevision,
            recordValue,
        ]);
        database
            .Setup(x =>
                x.ScriptEvaluateAsync(
                    It.IsAny<string>(),
                    It.IsAny<RedisKey[]?>(),
                    It.IsAny<RedisValue[]?>(),
                    CommandFlags.None
                )
            )
            .ReturnsAsync(reply)
            .Verifiable();
        var service = CreateService(server);
        var prefix = keyspace.CreateKey("a");
        var request = new RecordPageRequest(1);

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await service.ListAsync(prefix, request, null, cancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task ListAsync_AsManyRecordsAsTheLimit_ReturnsThem()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (server, database) = CreateServer();
        var keyspace = new Keyspace("prod");
        var status = RedisResult.Create((RedisValue)0, ResultType.Integer);
        var revision = RedisResult.Create((RedisValue)"7");
        var token = RedisResult.Create((RedisValue)"");
        var firstName = RedisResult.Create((RedisValue)"0:ta");
        var secondName = RedisResult.Create((RedisValue)"0:tb");
        var recordRevision = RedisResult.Create((RedisValue)"5");
        var recordValue = RedisResult.Create((RedisValue)"v");
        var reply = RedisResult.Create([
            status,
            revision,
            token,
            firstName,
            recordRevision,
            recordValue,
            secondName,
            recordRevision,
            recordValue,
        ]);
        database
            .Setup(x =>
                x.ScriptEvaluateAsync(
                    It.IsAny<string>(),
                    It.IsAny<RedisKey[]?>(),
                    It.IsAny<RedisValue[]?>(),
                    CommandFlags.None
                )
            )
            .ReturnsAsync(reply)
            .Verifiable();
        var service = CreateService(server);
        var prefix = keyspace.CreateKey("a");
        var request = new RecordPageRequest(2);

        var result = await service.ListAsync(prefix, request, null, cancellationToken);

        Assert.Equal(2, result.Records.Length);
    }

    #endregion
}
