// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Leases;

namespace NCode.Coordination.Etcd.Tests.Leases;

public sealed class EtcdLeaseTermTests
{
    #region ToSeconds Tests

    [Theory]
    [InlineData(1, 2)]
    [InlineData(1_000, 2)]
    [InlineData(2_000, 2)]
    [InlineData(2_001, 3)]
    [InlineData(10_000, 10)]
    public void ToSeconds_TimeToLive_RoundsUpToAtLeastTwo(long milliseconds, long expected)
    {
        var seconds = EtcdLeaseTerm.ToSeconds(TimeSpan.FromMilliseconds(milliseconds));

        Assert.Equal(expected, seconds);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ToSeconds_ZeroOrLess_Throws(long milliseconds)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            EtcdLeaseTerm.ToSeconds(TimeSpan.FromMilliseconds(milliseconds))
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    #endregion

    #region ReuseWindowSeconds Tests

    [Theory]
    [InlineData(2, 0)]
    [InlineData(7, 0)]
    [InlineData(8, 1)]
    [InlineData(100, 12)]
    [InlineData(1_000, 60)]
    public void ReuseWindowSeconds_Seconds_ReturnsAnEighthUpToSixty(long seconds, long expected)
    {
        Assert.Equal(expected, EtcdLeaseTerm.ReuseWindowSeconds(seconds));
    }

    #endregion
}
