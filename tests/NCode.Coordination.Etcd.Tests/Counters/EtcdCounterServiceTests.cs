// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Values;

namespace NCode.Coordination.Etcd.Counters.Tests;

public sealed class EtcdCounterServiceTests(EtcdServers servers) : IDisposable
{
    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static TimeSpan Minute { get; } = TimeSpan.FromMinutes(1);

    private static TimeToLive TimeToLive { get; } = new(Minute);

    private static EtcdKeys CreateKeys() => new(EtcdTestScope.KeyPrefix);

    private static EtcdConflicts CreateConflicts()
    {
        var start = new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);
        var time = new FakeTimeProvider(start);
        var jitter = new EtcdRandomJitter();

        return new EtcdConflicts(1, time, jitter);
    }

    private static string StoredCount(CoordinationKey key, long count)
    {
        var value = EtcdStates.Write(key, count);

        return Convert.ToBase64String(value);
    }

    private EtcdTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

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

    #region IncrementAsync Tests

    [Fact]
    public async Task IncrementAsync_NullKey_Throws()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .IncrementAsync(null!, 1, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public async Task IncrementAsync_NullTimeToLive_Throws()
    {
        var service = CreateService();
        var key = Keyspace.CreateKey("a");

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .IncrementAsync(key, 1, null!, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    #endregion

    #region ReadAsync Tests

    [Fact]
    public async Task ReadAsync_NullKey_Throws()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.ReadAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("key", exception.ParamName);
    }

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

    #region ResetAsync Tests

    [Fact]
    public async Task ResetAsync_NullKey_Throws()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.ResetAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("key", exception.ParamName);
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

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task IncrementBatchAsync_WhenEtcdEndedThePooledLeaseOfEachTerm_GrantsEachAgainAndApplies(
        string release
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var setup = new EtcdServiceSetup<(EtcdLeases Leases, EtcdCounterService Service)>(
            servers,
            (server, leases, keys) =>
            {
                var conflicts = CreateConflicts();
                var service = new EtcdCounterService(server, leases, keys, conflicts);
                return (leases, service);
            }
        );
        var (_, created) = setup.Create(release);
        var (leases, service) = created;
        var twoMinutes = TimeSpan.FromMinutes(2);
        var longer = new TimeToLive(twoMinutes);
        var pooledShorter = setup.Keyspace.CreateKey("pooled-shorter");
        var pooledLonger = setup.Keyspace.CreateKey("pooled-longer");
        var shorter = setup.Keyspace.CreateKey("shorter");
        var longerKey = setup.Keyspace.CreateKey("longer");
        var firstShorter = new CounterIncrement(pooledShorter, 1, long.MaxValue, TimeToLive);
        var firstLonger = new CounterIncrement(pooledLonger, 1, long.MaxValue, longer);
        CounterIncrement[] pooling = [firstShorter, firstLonger];
        await service.IncrementBatchAsync(pooling, null, cancellationToken);
        var foundShorter = leases.Pool.TryFind(60, out var shorterLease);
        var foundLonger = leases.Pool.TryFind(120, out var longerLease);
        Assert.True(foundShorter);
        Assert.NotNull(shorterLease);
        Assert.True(foundLonger);
        Assert.NotNull(longerLease);
        await leases.RevokeAsync(shorterLease.Id, cancellationToken);
        await leases.RevokeAsync(longerLease.Id, cancellationToken);
        var secondShorter = new CounterIncrement(shorter, 1, long.MaxValue, TimeToLive);
        var secondLonger = new CounterIncrement(longerKey, 1, long.MaxValue, longer);
        CounterIncrement[] batch = [secondShorter, secondLonger];

        var result = await service.IncrementBatchAsync(batch, null, cancellationToken);

        Assert.Equal([1L, 1L], result.Counts);
        Assert.Null(result.ExceededIndex);
        Assert.Equal(2, leases.Pool.Count);
    }

    #endregion
}
