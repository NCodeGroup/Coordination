// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Counters.Tests;

public sealed class ConsulCounterServiceTests : IDisposable
{
    private const string CounterPath = "ncode-coordination/prod/ttcell/_c/tc/";

    private const string CounterRoute = "/v1/kv/" + CounterPath;

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static CoordinationKey Key { get; } = Keyspace.CreateKey("c");

    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static TimeSpan Minute { get; } = TimeSpan.FromMinutes(1);

    private static TimeToLive TimeToLive { get; } = new(Minute);

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private static ConsulScriptedAnswer StoredCount(
        long count,
        ulong modifyIndex,
        DateTimeOffset deadline
    )
    {
        var value = ConsulStates.WriteCount(Key, count);
        var flags = (ulong)deadline.ToUnixTimeMilliseconds();
        var entry = new ConsulKvEntry
        {
            Key = CounterPath,
            Value = value,
            Flags = flags,
            ModifyIndex = modifyIndex,
        };

        return ConsulScriptedAnswer.Stored(entry);
    }

    private ConsulCounterService CreateService(ConsulScriptedHandler handler)
    {
        var time = new FakeTimeProvider(Start);
        var store = ConsulScriptedServers.CreateStore(Scope, handler, time);

        var tallies = ConsulScriptedServers.CreateCounterTallies(store);

        return new ConsulCounterService(store, tallies);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullStore_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = ConsulScriptedServers.CreateStore(Scope, handler, TimeProvider.System);
        var tallies = ConsulScriptedServers.CreateCounterTallies(store);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulCounterService(null!, tallies)
        );

        Assert.Equal("store", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullTallies_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = ConsulScriptedServers.CreateStore(Scope, handler, TimeProvider.System);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulCounterService(store, null!)
        );

        Assert.Equal("tallies", exception.ParamName);
    }

    #endregion

    #region BatchSizeMessage Property Tests

    [Fact]
    public void BatchSizeMessage_Always_NamesTheLargestBatch()
    {
        const string expected = "A batch has 1 to 16 increments.";

        var message = ConsulCounterService.BatchSizeMessage;

        Assert.Equal(expected, message);
    }

    #endregion

    #region IncrementAsync Tests

    [Fact]
    public async Task IncrementAsync_NullKey_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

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
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .IncrementAsync(Key, 1, null!, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    [Fact]
    public async Task IncrementAsync_AmountOfZero_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            service
                .IncrementAsync(Key, 0, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("amount", exception.ParamName);
    }

    [Fact]
    public async Task IncrementAsync_OptionsWithAnExtension_ThrowsUnsupported()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);
        var extensions = ImmutableDictionary<string, string>.Empty.Add("consul.unknown", "on");
        var options = new OperationOptions { Extensions = extensions };

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .IncrementAsync(Key, 1, TimeToLive, options, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
    }

    [Fact]
    public async Task IncrementAsync_PastTheLargestCount_ThrowsLimitExceededNotAppliedWithTheOverflowMessage()
    {
        var value = ConsulStates.WriteCount(Key, long.MaxValue);
        var deadline = (ulong)Start.AddHours(1).ToUnixTimeMilliseconds();
        var entry = new ConsulKvEntry
        {
            Key = CounterPath,
            Value = value,
            Flags = deadline,
            ModifyIndex = 3,
        };
        var stored = ConsulScriptedAnswer.Stored(entry);
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);
        const string expected = "The counter would pass the largest count.";

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .IncrementAsync(Key, 1, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(expected, exception.Message);
    }

    [Fact]
    public async Task IncrementAsync_CounterChangedBeforeTheWrite_ReturnsTheCountAfterTheChange()
    {
        var live = Start.AddHours(1);
        var first = StoredCount(4, 3, live);
        var changed = ConsulScriptedAnswer.RolledBack(0);
        var second = StoredCount(5, 4, live);
        var handler = new ConsulScriptedHandler(
            first,
            changed,
            second,
            ConsulScriptedAnswer.Applied
        );
        var service = CreateService(handler);

        var count = await service.IncrementAsync(
            Key,
            1,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(6, count);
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
    public async Task ReadAsync_CounterPastItsDeadline_ReturnsZero()
    {
        var past = Start.AddSeconds(-1);
        var stored = StoredCount(7, 3, past);
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);

        var count = await service.ReadAsync(Key, null, TestContext.Current.CancellationToken);

        Assert.Equal(0, count);
    }

    #endregion

    #region ResetAsync Tests

    [Fact]
    public async Task ResetAsync_NullKey_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.ResetAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public async Task ResetAsync_Key_SendsOneDeleteOfItsKey()
    {
        var deleted = ConsulScriptedAnswer.Ok("true");
        var handler = new ConsulScriptedHandler(deleted);
        var service = CreateService(handler);

        await service.ResetAsync(Key, null, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Delete, request.Method);
        Assert.Equal(CounterRoute, request.Target);
    }

    #endregion

    #region IncrementBatchAsync Tests

    [Fact]
    public async Task IncrementBatchAsync_NullIncrements_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.IncrementBatchAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("increments", exception.ParamName);
    }

    [Fact]
    public async Task IncrementBatchAsync_BatchWithANullIncrement_ThrowsWithTheNullIncrementMessage()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);
        var increment = new CounterIncrement(Key, 1, 5, TimeToLive);
        CounterIncrement[] increments = [increment, null!];
        const string expected = "A batch holds no null increment. (Parameter 'increments')";

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service
                .IncrementBatchAsync(increments, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("increments", exception.ParamName);
        Assert.Equal(expected, exception.Message);
    }

    [Fact]
    public async Task IncrementBatchAsync_NoIncrement_ThrowsWithTheBatchSizeMessage()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);
        CounterIncrement[] increments = [];
        const string expected = "A batch has 1 to 16 increments. (Parameter 'increments')";

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service
                .IncrementBatchAsync(increments, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("increments", exception.ParamName);
        Assert.Equal(expected, exception.Message);
    }

    [Fact]
    public async Task IncrementBatchAsync_SeventeenIncrements_ThrowsWithTheBatchSizeMessage()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);
        var increment = new CounterIncrement(Key, 1, long.MaxValue, TimeToLive);
        var increments = new CounterIncrement[CoordinationLimits.MaxBatchIncrements + 1];
        Array.Fill(increments, increment);
        const string expected = "A batch has 1 to 16 increments. (Parameter 'increments')";

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service
                .IncrementBatchAsync(increments, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("increments", exception.ParamName);
        Assert.Equal(expected, exception.Message);
    }

    [Fact]
    public async Task IncrementBatchAsync_IncrementsInTwoKeyspaces_ThrowsWithTheOneKeyspaceMessage()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);
        var other = new Keyspace("prod", "tother");
        var otherKey = other.CreateKey("c");
        var first = new CounterIncrement(Key, 1, long.MaxValue, TimeToLive);
        var second = new CounterIncrement(otherKey, 1, long.MaxValue, TimeToLive);
        CounterIncrement[] increments = [first, second];
        const string expected =
            "Every increment of a batch is in one keyspace. (Parameter 'increments')";

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service
                .IncrementBatchAsync(increments, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("increments", exception.ParamName);
        Assert.Equal(expected, exception.Message);
    }

    [Fact]
    public async Task IncrementBatchAsync_OneIncrement_ReturnsItsCount()
    {
        var handler = new ConsulScriptedHandler(
            ConsulScriptedAnswer.NotFound,
            ConsulScriptedAnswer.Applied
        );
        var service = CreateService(handler);
        var increment = new CounterIncrement(Key, 1, long.MaxValue, TimeToLive);
        CounterIncrement[] increments = [increment];
        long[] expected = [1];

        var result = await service.IncrementBatchAsync(
            increments,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(expected, result.Counts);
    }

    [Fact]
    public async Task IncrementBatchAsync_SixteenIncrements_ReturnsACountForEach()
    {
        var handler = new ConsulScriptedHandler(
            ConsulScriptedAnswer.NotFound,
            ConsulScriptedAnswer.Applied
        );
        var service = CreateService(handler);
        var increment = new CounterIncrement(Key, 1, long.MaxValue, TimeToLive);
        var increments = new CounterIncrement[CoordinationLimits.MaxBatchIncrements];
        Array.Fill(increments, increment);

        var result = await service.IncrementBatchAsync(
            increments,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(CoordinationLimits.MaxBatchIncrements, result.Counts.Length);
    }

    [Fact]
    public async Task IncrementBatchAsync_FirstIncrementPastItsLimit_ReportsItExceeded()
    {
        var handler = new ConsulScriptedHandler(
            ConsulScriptedAnswer.NotFound,
            ConsulScriptedAnswer.NotFound,
            ConsulScriptedAnswer.Applied
        );
        var service = CreateService(handler);
        var otherKey = Keyspace.CreateKey("d");
        var first = new CounterIncrement(Key, 5, 3, TimeToLive);
        var second = new CounterIncrement(otherKey, 1, long.MaxValue, TimeToLive);
        CounterIncrement[] increments = [first, second];

        var result = await service.IncrementBatchAsync(
            increments,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(0, result.ExceededIndex);
    }

    #endregion
}
