// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;

namespace NCode.Coordination.Etcd.Leases.Tests;

public sealed class EtcdLeasePoolTests
{
    private static FakeTimeProvider CreateTime()
    {
        var start = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

        return new FakeTimeProvider(start);
    }

    private static EtcdGrantedLease Grant(FakeTimeProvider time, long id, long seconds)
    {
        var timestamp = time.GetTimestamp();

        return new EtcdGrantedLease(id, seconds, timestamp);
    }

    #region TryFind Tests

    [Fact]
    public void TryFind_WhenTheRemainingIsWithinTheWindow_ReturnsTheLease()
    {
        var time = CreateTime();
        var pool = new EtcdLeasePool(time);
        var granted = Grant(time, 1, 18);
        pool.Add(granted);
        var elapsed = TimeSpan.FromSeconds(1);

        time.Advance(elapsed);
        var found = pool.TryFind(16, out var lease);

        Assert.True(found);
        Assert.Same(granted, lease);
    }

    [Fact]
    public void TryFind_WhenTheRemainingIsBelowTheSeconds_ReturnsFalseAndKeepsTheLease()
    {
        var time = CreateTime();
        var pool = new EtcdLeasePool(time);
        var granted = Grant(time, 1, 18);
        pool.Add(granted);
        var elapsed = TimeSpan.FromSeconds(3);

        time.Advance(elapsed);
        var found = pool.TryFind(16, out var lease);

        Assert.False(found);
        Assert.Null(lease);
        Assert.Equal(1, pool.Count);
    }

    [Fact]
    public void TryFind_WhenTheLeaseHasEnded_ReturnsFalseAndKeepsTheLease()
    {
        var time = CreateTime();
        var pool = new EtcdLeasePool(time);
        var granted = Grant(time, 1, 18);
        pool.Add(granted);
        var elapsed = TimeSpan.FromSeconds(18);

        time.Advance(elapsed);
        var found = pool.TryFind(16, out var lease);

        Assert.False(found);
        Assert.Null(lease);
        Assert.Equal(1, pool.Count);
    }

    [Fact]
    public void TryFind_WhenTheRemainingIsAboveTheWindow_ReturnsFalse()
    {
        var time = CreateTime();
        var pool = new EtcdLeasePool(time);
        var granted = Grant(time, 1, 100);
        pool.Add(granted);

        var found = pool.TryFind(16, out var lease);

        Assert.False(found);
        Assert.Null(lease);
    }

    [Fact]
    public void TryFind_WhenTheWindowIsZero_ReturnsFalse()
    {
        var time = CreateTime();
        var pool = new EtcdLeasePool(time);
        var granted = Grant(time, 1, 2);
        pool.Add(granted);

        var found = pool.TryFind(2, out var lease);

        Assert.False(found);
        Assert.Null(lease);
    }

    [Theory]
    [InlineData(16, 0, true)]
    [InlineData(16, -1, false)]
    [InlineData(18, 0, true)]
    [InlineData(18, 1, false)]
    public void TryFind_AtAnEdgeOfTheWindow_FindsTheLeaseOnlyInsideIt(
        int remainingSeconds,
        int ticksOver,
        bool expected
    )
    {
        // A write of 16 seconds may reuse a lease with 16 to 18 seconds left. A lease granted for 18 seconds never
        // has more than 18 left, so this one is granted for 19, and the clock moves until the time left is the edge
        // and the ticks over it.
        var time = CreateTime();
        var pool = new EtcdLeasePool(time);
        var granted = Grant(time, 1, 19);
        pool.Add(granted);
        var term = TimeSpan.FromSeconds(19);
        var edge = TimeSpan.FromSeconds(remainingSeconds);
        var over = TimeSpan.FromTicks(ticksOver);
        var elapsed = term - edge - over;

        time.Advance(elapsed);
        var found = pool.TryFind(16, out _);

        Assert.Equal(expected, found);
    }

    #endregion

    #region DropEnded Tests

    [Fact]
    public void DropEnded_WhenTheLeaseHasEnded_DropsIt()
    {
        var time = CreateTime();
        var pool = new EtcdLeasePool(time);
        var granted = Grant(time, 1, 18);
        pool.Add(granted);
        var elapsed = TimeSpan.FromSeconds(18);

        time.Advance(elapsed);
        pool.DropEnded();

        Assert.Equal(0, pool.Count);
    }

    [Fact]
    public void DropEnded_WhenTheLeaseHasTimeLeft_KeepsIt()
    {
        var time = CreateTime();
        var pool = new EtcdLeasePool(time);
        var granted = Grant(time, 1, 18);
        pool.Add(granted);
        var elapsed = TimeSpan.FromSeconds(17);

        time.Advance(elapsed);
        pool.DropEnded();

        Assert.Equal(1, pool.Count);
    }

    #endregion

    #region Drop Tests

    [Fact]
    public void Drop_WhenAnIdIsGiven_KeepsTheOtherLease()
    {
        var time = CreateTime();
        var pool = new EtcdLeasePool(time);
        var kept = Grant(time, 2, 18);
        var dropped = Grant(time, 1, 18);
        pool.Add(dropped);
        pool.Add(kept);

        pool.Drop(1);
        var found = pool.TryFind(16, out var lease);

        Assert.Equal(1, pool.Count);
        Assert.True(found);
        Assert.Same(kept, lease);
    }

    #endregion
}
