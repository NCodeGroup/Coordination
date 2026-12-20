// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Values;

namespace NCode.Coordination.Etcd.Counters.Tests;

public sealed class EtcdCounterServiceTests : IDisposable
{
    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static TimeSpan Minute { get; } = TimeSpan.FromMinutes(1);

    private static TimeToLive TimeToLive { get; } = new(Minute);

    private EtcdTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private static EtcdKeys CreateKeys() => new(EtcdTestScope.KeyPrefix);

    private static EtcdConflicts CreateConflicts()
    {
        var jitter = new EtcdRandomJitter();

        return new EtcdConflicts(1, TimeProvider.System, jitter);
    }

    private static string StoredCount(CoordinationKey key, long count)
    {
        var value = EtcdStates.Write(key, count);

        return Convert.ToBase64String(value);
    }

    private EtcdCounterService CreateService(params IEnumerable<string> answers)
    {
        var server = EtcdScriptedServers.Create(Scope, answers);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = CreateKeys();
        var conflicts = CreateConflicts();

        return new EtcdCounterService(server, leases, keys, conflicts);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullServer_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = CreateKeys();
        var conflicts = CreateConflicts();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdCounterService(null!, leases, keys, conflicts)
        );

        Assert.Equal("server", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullLeases_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var keys = CreateKeys();
        var conflicts = CreateConflicts();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdCounterService(server, null!, keys, conflicts)
        );

        Assert.Equal("leases", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullKeys_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var conflicts = CreateConflicts();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdCounterService(server, leases, null!, conflicts)
        );

        Assert.Equal("keys", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullConflicts_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdCounterService(server, leases, keys, null!)
        );

        Assert.Equal("conflicts", exception.ParamName);
    }

    #endregion

    #region ReadAsync Tests

    [Fact]
    public async Task ReadAsync_ValueTheProviderDidNotWrite_ThrowsUnavailable()
    {
        const string notJson = "bm90IGpzb24=";
        var answer = $$"""{"kvs":[{"value":"{{notJson}}"}]}""";
        var service = CreateService(answer);
        var key = Keyspace.CreateKey("a");

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service.ReadAsync(key, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdStates.UnreadableMessage, exception.Message);
    }

    #endregion

    #region IncrementBatchAsync Tests

    [Fact]
    public async Task IncrementBatchAsync_NullIncrements_Throws()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.IncrementBatchAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("increments", exception.ParamName);
    }

    [Fact]
    public async Task IncrementBatchAsync_NoIncrement_Throws()
    {
        var service = CreateService();
        CounterIncrement[] batch = [];

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.IncrementBatchAsync(batch, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("increments", exception.ParamName);
        Assert.StartsWith(
            EtcdCounterService.BatchSizeMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task IncrementBatchAsync_TooManyIncrements_Throws()
    {
        var service = CreateService();
        var key = Keyspace.CreateKey("a");
        var increment = new CounterIncrement(key, 1, long.MaxValue, TimeToLive);
        var count = CoordinationLimits.MaxBatchIncrements + 1;
        var batch = Enumerable.Repeat(increment, count).ToArray();

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.IncrementBatchAsync(batch, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("increments", exception.ParamName);
        Assert.StartsWith(
            EtcdCounterService.BatchSizeMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task IncrementBatchAsync_NullIncrement_Throws()
    {
        var service = CreateService();
        CounterIncrement[] batch = [null!];

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.IncrementBatchAsync(batch, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("increments", exception.ParamName);
        Assert.StartsWith(
            EtcdCounterService.NullIncrementMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task IncrementBatchAsync_KeyspacesDiffer_Throws()
    {
        var service = CreateService();
        var other = new Keyspace("prod", "tother");
        var firstKey = Keyspace.CreateKey("a");
        var secondKey = other.CreateKey("a");
        var first = new CounterIncrement(firstKey, 1, long.MaxValue, TimeToLive);
        var second = new CounterIncrement(secondKey, 1, long.MaxValue, TimeToLive);
        CounterIncrement[] batch = [first, second];

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.IncrementBatchAsync(batch, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("increments", exception.ParamName);
        Assert.StartsWith(
            EtcdCounterService.OneKeyspaceMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task IncrementBatchAsync_SumPastTheLargestCount_ThrowsLimitExceeded()
    {
        var key = Keyspace.CreateKey("a");
        var stored = StoredCount(key, long.MaxValue);
        var answer =
            $$$"""{"succeeded":true,"responses":[{"response_range":{"kvs":[{"value":"{{{stored}}}","mod_revision":"3"}]}}]}""";
        var service = CreateService(answer);
        var increment = new CounterIncrement(key, 1, long.MaxValue, TimeToLive);
        CounterIncrement[] batch = [increment];

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service.IncrementBatchAsync(batch, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdCounterService.OverflowMessage, exception.Message);
    }

    [Theory]
    [InlineData("""{"succeeded":true,"responses":[]}""")]
    [InlineData("""{"succeeded":true,"responses":[{}]}""")]
    public async Task IncrementBatchAsync_ReadAnswersWithoutTheRangeItAskedFor_ThrowsUnavailable(
        string answer
    )
    {
        var service = CreateService(answer);
        var key = Keyspace.CreateKey("a");
        var increment = new CounterIncrement(key, 1, long.MaxValue, TimeToLive);
        CounterIncrement[] batch = [increment];

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service.IncrementBatchAsync(batch, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdCounterService.MissingRangeMessage, exception.Message);
    }

    #endregion
}
