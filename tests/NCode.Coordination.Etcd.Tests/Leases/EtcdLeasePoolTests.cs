// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Etcd.Leases;

namespace NCode.Coordination.Etcd.Tests.Leases;

public sealed class EtcdLeasePoolTests
{
    private static FakeTimeProvider CreateTime() =>
        new(new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero));

    private static EtcdGrantedLease Grant(FakeTimeProvider time, long id, long seconds) =>
        new(id, seconds, time.GetTimestamp());

    #region TryFind Tests

    [Fact]
    public void TryFind_WhenTheRemainingIsWithinTheWindow_ReturnsTheLease()
    {
        var time = CreateTime();
        var pool = new EtcdLeasePool(time);
        var granted = Grant(time, 1, 18);
        pool.Add(granted);

        time.Advance(TimeSpan.FromSeconds(1));
        var found = pool.TryFind(16, out var lease);

        Assert.True(found);
        Assert.Same(granted, lease);
    }

    [Fact]
    public void TryFind_WhenTheRemainingIsBelowTheSeconds_ReturnsFalseAndKeepsTheLease()
    {
        var time = CreateTime();
        var pool = new EtcdLeasePool(time);
        pool.Add(Grant(time, 1, 18));

        time.Advance(TimeSpan.FromSeconds(3));
        var found = pool.TryFind(16, out var lease);

        Assert.False(found);
        Assert.Null(lease);
        Assert.Equal(1, pool.Count);
    }

    [Fact]
    public void TryFind_WhenTheLeaseHasEnded_DropsIt()
    {
        var time = CreateTime();
        var pool = new EtcdLeasePool(time);
        pool.Add(Grant(time, 1, 18));

        time.Advance(TimeSpan.FromSeconds(18));
        var found = pool.TryFind(16, out var lease);

        Assert.False(found);
        Assert.Null(lease);
        Assert.Equal(0, pool.Count);
    }

    [Fact]
    public void TryFind_WhenTheRemainingIsAboveTheWindow_ReturnsFalse()
    {
        var time = CreateTime();
        var pool = new EtcdLeasePool(time);
        pool.Add(Grant(time, 1, 100));

        var found = pool.TryFind(16, out var lease);

        Assert.False(found);
        Assert.Null(lease);
    }

    [Fact]
    public void TryFind_WhenTheWindowIsZero_ReturnsFalse()
    {
        var time = CreateTime();
        var pool = new EtcdLeasePool(time);
        pool.Add(Grant(time, 1, 2));

        var found = pool.TryFind(2, out var lease);

        Assert.False(found);
        Assert.Null(lease);
    }

    #endregion

    #region Drop Tests

    [Fact]
    public void Drop_WhenAnIdIsGiven_KeepsTheOtherLease()
    {
        var time = CreateTime();
        var pool = new EtcdLeasePool(time);
        var kept = Grant(time, 2, 18);
        pool.Add(Grant(time, 1, 18));
        pool.Add(kept);

        pool.Drop(1);
        var found = pool.TryFind(16, out var lease);

        Assert.Equal(1, pool.Count);
        Assert.True(found);
        Assert.Same(kept, lease);
    }

    #endregion
}
