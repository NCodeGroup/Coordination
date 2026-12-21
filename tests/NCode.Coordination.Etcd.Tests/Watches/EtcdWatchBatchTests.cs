// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Watches.Tests;

public sealed class EtcdWatchBatchTests
{
    #region Resync Property Tests

    [Fact]
    public void Resync_Always_IsResyncWithNoChange()
    {
        var batch = EtcdWatchBatch.Resync;

        Assert.True(batch.IsResync);
        Assert.Empty(batch.Events);
    }

    #endregion

    #region Of Tests

    [Fact]
    public void Of_Changes_HoldsThemAndIsNotResync()
    {
        var change = new EtcdWatchEvent();
        EtcdWatchEvent[] events = [change];

        var batch = EtcdWatchBatch.Of(events);

        Assert.False(batch.IsResync);
        Assert.Same(events, batch.Events);
    }

    [Fact]
    public void Of_NullChanges_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => EtcdWatchBatch.Of(null!));

        Assert.Equal("events", exception.ParamName);
    }

    [Fact]
    public void Of_NoChange_Throws()
    {
        var exception = Assert.Throws<ArgumentException>(() => EtcdWatchBatch.Of([]));

        Assert.Equal("events", exception.ParamName);
    }

    #endregion
}
