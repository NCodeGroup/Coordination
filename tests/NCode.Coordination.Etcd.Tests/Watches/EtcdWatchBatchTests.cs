// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Watches.Tests;

public sealed class EtcdWatchBatchTests
{
    #region Compacted Property Tests

    [Fact]
    public void Compacted_Always_IsCompactedWithNoChange()
    {
        var batch = EtcdWatchBatch.Compacted;

        Assert.True(batch.IsCompacted);
        Assert.Empty(batch.Events);
    }

    #endregion

    #region Of Tests

    [Fact]
    public void Of_Changes_HoldsThemAndIsNotCompacted()
    {
        var change = new EtcdWatchEvent();
        EtcdWatchEvent[] events = [change];

        var batch = EtcdWatchBatch.Of(events);

        Assert.False(batch.IsCompacted);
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
