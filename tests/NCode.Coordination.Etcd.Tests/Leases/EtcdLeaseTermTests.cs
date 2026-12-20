// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Leases.Tests;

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
        var timeToLive = TimeSpan.FromMilliseconds(milliseconds);

        var seconds = EtcdLeaseTerm.ToSeconds(timeToLive);

        Assert.Equal(expected, seconds);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ToSeconds_ZeroOrLess_Throws(long milliseconds)
    {
        var timeToLive = TimeSpan.FromMilliseconds(milliseconds);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            EtcdLeaseTerm.ToSeconds(timeToLive)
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
    [InlineData(479, 59)]
    [InlineData(480, 60)]
    [InlineData(1_000, 60)]
    public void ReuseWindowSeconds_Seconds_ReturnsAnEighthUpToSixty(long seconds, long expected)
    {
        var window = EtcdLeaseTerm.ReuseWindowSeconds(seconds);

        Assert.Equal(expected, window);
    }

    #endregion
}
