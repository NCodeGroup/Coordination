// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Expiry.Tests;

public sealed class ConsulSessionTermTests
{
    #region ToSeconds Tests

    [Theory]
    [InlineData(1, 10)]
    [InlineData(10_000, 10)]
    [InlineData(10_001, 11)]
    [InlineData(86_400_000, 86_400)]
    public void ToSeconds_TimeToLive_RoundsUpToAtLeastTen(long milliseconds, long expected)
    {
        var timeToLive = TimeSpan.FromMilliseconds(milliseconds);

        var seconds = ConsulSessionTerm.ToSeconds(timeToLive);

        Assert.Equal(expected, seconds);
    }

    [Fact]
    public void ToSeconds_AboveMaximum_ThrowsKnownLimitExceeded()
    {
        var timeToLive = TimeSpan.FromMilliseconds(86_400_001);

        var exception = Assert.Throws<CoordinationException>(() =>
            ConsulSessionTerm.ToSeconds(timeToLive)
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(
            "A Consul session lives at most 86,400 seconds, and 86,401 were asked for.",
            exception.Message
        );
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ToSeconds_ZeroOrLess_Throws(long milliseconds)
    {
        var timeToLive = TimeSpan.FromMilliseconds(milliseconds);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            ConsulSessionTerm.ToSeconds(timeToLive)
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    #endregion

    #region Format Tests

    [Fact]
    public void Format_Seconds_AppendsS()
    {
        var text = ConsulSessionTerm.Format(10);

        Assert.Equal("10s", text);
    }

    #endregion
}
