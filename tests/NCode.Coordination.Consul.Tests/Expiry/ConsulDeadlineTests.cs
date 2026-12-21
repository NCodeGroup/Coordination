// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;

namespace NCode.Coordination.Consul.Expiry.Tests;

public sealed class ConsulDeadlineTests
{
    private const long StartMilliseconds = 1_767_225_600_000;

    #region Now Tests

    [Fact]
    public void Now_TimeProvider_ReturnsUnixMilliseconds()
    {
        var start = DateTimeOffset.FromUnixTimeMilliseconds(StartMilliseconds + 7);
        var timeProvider = new FakeTimeProvider(start);

        var now = ConsulDeadline.Now(timeProvider);

        Assert.Equal(StartMilliseconds + 7, now);
    }

    [Fact]
    public void Now_NullTimeProvider_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => ConsulDeadline.Now(null!));

        Assert.Equal("timeProvider", exception.ParamName);
    }

    #endregion

    #region From Tests

    [Fact]
    public void From_WholeSeconds_AddsThem()
    {
        var duration = TimeSpan.FromSeconds(2);
        var timeToLive = new TimeToLive(duration);

        var deadline = ConsulDeadline.From(StartMilliseconds, timeToLive);

        Assert.Equal(1_767_225_602_000UL, deadline);
    }

    [Fact]
    public void From_FractionOfMillisecond_RoundsUp()
    {
        var duration = TimeSpan.FromTicks(15_000);
        var timeToLive = new TimeToLive(duration);

        var deadline = ConsulDeadline.From(StartMilliseconds, timeToLive);

        Assert.Equal(1_767_225_600_002UL, deadline);
    }

    [Fact]
    public void From_NullTimeToLive_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulDeadline.From(StartMilliseconds, null!)
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    #endregion

    #region IsPast Tests

    [Fact]
    public void IsPast_ZeroFlags_ReturnsFalse()
    {
        var isPast = ConsulDeadline.IsPast(0, StartMilliseconds);

        Assert.False(isPast);
    }

    [Fact]
    public void IsPast_AtDeadline_ReturnsTrue()
    {
        var isPast = ConsulDeadline.IsPast(1_767_225_602_000UL, 1_767_225_602_000);

        Assert.True(isPast);
    }

    [Fact]
    public void IsPast_BeforeDeadline_ReturnsFalse()
    {
        var isPast = ConsulDeadline.IsPast(1_767_225_602_000UL, 1_767_225_601_999);

        Assert.False(isPast);
    }

    #endregion

    #region BucketOf Tests

    [Theory]
    [InlineData(1_767_225_600_000UL, 1_767_225_600)]
    [InlineData(1_767_225_600_001UL, 1_767_225_610)]
    [InlineData(1_767_225_601_000UL, 1_767_225_610)]
    public void BucketOf_Deadline_RoundsUpToTenSeconds(ulong deadline, long expected)
    {
        var bucket = ConsulDeadline.BucketOf(deadline);

        Assert.Equal(expected, bucket);
    }

    #endregion

    #region ConsulSessionTerm.ToSeconds Tests

    [Theory]
    [InlineData(1, 10)]
    [InlineData(10_000, 10)]
    [InlineData(10_001, 11)]
    [InlineData(86_400_000, 86_400)]
    public void SessionTermToSeconds_TimeToLive_RoundsUpToAtLeastTen(
        long milliseconds,
        long expected
    )
    {
        var timeToLive = TimeSpan.FromMilliseconds(milliseconds);

        var seconds = ConsulSessionTerm.ToSeconds(timeToLive);

        Assert.Equal(expected, seconds);
    }

    [Fact]
    public void SessionTermToSeconds_AboveMaximum_ThrowsKnownLimitExceeded()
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
    public void SessionTermToSeconds_ZeroOrLess_Throws(long milliseconds)
    {
        var timeToLive = TimeSpan.FromMilliseconds(milliseconds);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            ConsulSessionTerm.ToSeconds(timeToLive)
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    #endregion

    #region ConsulSessionTerm.Format Tests

    [Fact]
    public void SessionTermFormat_Seconds_AppendsS()
    {
        var text = ConsulSessionTerm.Format(10);

        Assert.Equal("10s", text);
    }

    #endregion
}
