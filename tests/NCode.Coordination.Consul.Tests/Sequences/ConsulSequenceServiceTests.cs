// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Sequences.Tests;

public sealed class ConsulSequenceServiceTests : IDisposable
{
    private const string SequencePath = "ncode-coordination/prod/tcell/_q/tq/";

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static CoordinationKey Key { get; } = Keyspace.CreateKey("q");

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private static ConsulScriptedAnswer StoredAt(long last, ulong modifyIndex)
    {
        var value = ConsulStates.WriteCount(Key, last);
        var entry = new ConsulKvEntry
        {
            Key = SequencePath,
            Value = value,
            ModifyIndex = modifyIndex,
        };

        return ConsulScriptedAnswer.Stored(entry);
    }

    private ConsulSequenceService CreateService(ConsulScriptedHandler handler)
    {
        var store = ConsulScriptedServers.CreateStore(Scope, handler, TimeProvider.System);

        var tallies = ConsulScriptedServers.CreateSequenceTallies(store);

        return new ConsulSequenceService(store, tallies);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullStore_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = ConsulScriptedServers.CreateStore(Scope, handler, TimeProvider.System);
        var tallies = ConsulScriptedServers.CreateSequenceTallies(store);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulSequenceService(null!, tallies)
        );

        Assert.Equal("store", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullTallies_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = ConsulScriptedServers.CreateStore(Scope, handler, TimeProvider.System);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulSequenceService(store, null!)
        );

        Assert.Equal("tallies", exception.ParamName);
    }

    #endregion

    #region NextAsync Tests

    [Fact]
    public async Task NextAsync_NullKey_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.NextAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public async Task NextAsync_AtTheLargestNumber_ThrowsLimitExceededNotAppliedWithTheExhaustedMessage()
    {
        var largest = StoredAt(long.MaxValue, 3);
        var handler = new ConsulScriptedHandler(largest);
        var service = CreateService(handler);
        const string expected = "The sequence would pass the largest number it holds.";

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service.NextAsync(Key, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(expected, exception.Message);
    }

    [Fact]
    public async Task NextAsync_SequenceChangedBeforeTheWrite_ReturnsTheNumberAfterTheChange()
    {
        var first = StoredAt(4, 3);
        var changed = ConsulScriptedAnswer.RolledBack(0);
        var second = StoredAt(5, 4);
        var handler = new ConsulScriptedHandler(
            first,
            changed,
            second,
            ConsulScriptedAnswer.Applied
        );
        var service = CreateService(handler);

        var next = await service.NextAsync(Key, null, TestContext.Current.CancellationToken);

        Assert.Equal(6, next);
    }

    #endregion

    #region ReserveAsync Tests

    [Fact]
    public async Task ReserveAsync_NullKey_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.ReserveAsync(null!, 1, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public async Task ReserveAsync_AbsentSequence_ReservesTheFirstBlock()
    {
        var handler = new ConsulScriptedHandler(
            ConsulScriptedAnswer.NotFound,
            ConsulScriptedAnswer.Applied
        );
        var service = CreateService(handler);

        var block = await service.ReserveAsync(Key, 3, null, TestContext.Current.CancellationToken);

        Assert.Equal(1, block.First);
        Assert.Equal(3, block.Count);
    }

    [Fact]
    public async Task ReserveAsync_SequenceChangedBeforeTheWrite_ReservesTheBlockAfterTheChange()
    {
        var first = StoredAt(4, 3);
        var changed = ConsulScriptedAnswer.RolledBack(0);
        var second = StoredAt(5, 4);
        var handler = new ConsulScriptedHandler(
            first,
            changed,
            second,
            ConsulScriptedAnswer.Applied
        );
        var service = CreateService(handler);

        var block = await service.ReserveAsync(Key, 3, null, TestContext.Current.CancellationToken);

        Assert.Equal(6, block.First);
    }

    #endregion
}
