// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Testing.Tests;

public sealed class SessionTimingTests
{
    private const string LongestEndMessage =
        "A session's longest end is at least its time to live, since no server ends a session before it.";

    private static TimeSpan TenSeconds { get; } = TimeSpan.FromSeconds(10);

    private static TimeSpan TwentyFiveSeconds { get; } = TimeSpan.FromSeconds(25);

    private static TimeToLive TimeToLive { get; } = new(TenSeconds);

    private static SessionTiming Timing { get; } = new(TimeToLive, TwentyFiveSeconds);

    #region Constructor Tests

    [Fact]
    public void Constructor_NullTimeToLive_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            new SessionTiming(null!, TwentyFiveSeconds)
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    [Fact]
    public void Constructor_LongestEndShorterThanTheTimeToLive_ThrowsForTheLongestEnd()
    {
        var shorter = TenSeconds - TimeSpan.FromTicks(1);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SessionTiming(TimeToLive, shorter)
        );

        Assert.Equal("longestEnd", exception.ParamName);
    }

    [Fact]
    public void Constructor_LongestEndShorterThanTheTimeToLive_ThrowsTheLongestEndMessage()
    {
        var shorter = TenSeconds - TimeSpan.FromTicks(1);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SessionTiming(TimeToLive, shorter)
        );

        Assert.StartsWith(LongestEndMessage, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Constructor_LongestEndEqualToTheTimeToLive_KeepsIt()
    {
        var timing = new SessionTiming(TimeToLive, TenSeconds);

        Assert.Equal(TenSeconds, timing.LongestEnd);
    }

    #endregion

    #region TimeToLive Property Tests

    [Fact]
    public void TimeToLive_Always_IsTheTimeToLiveGiven()
    {
        Assert.Same(TimeToLive, Timing.TimeToLive);
    }

    #endregion

    #region LongestEnd Property Tests

    [Fact]
    public void LongestEnd_Always_IsTheLongestEndGiven()
    {
        Assert.Equal(TwentyFiveSeconds, Timing.LongestEnd);
    }

    #endregion

    #region StillAlive Property Tests

    [Fact]
    public void StillAlive_Always_IsHalfTheTimeToLive()
    {
        var expected = TimeSpan.FromSeconds(5);

        Assert.Equal(expected, Timing.StillAlive);
    }

    #endregion

    #region BeforeExpiry Property Tests

    [Fact]
    public void BeforeExpiry_Always_IsThreeQuartersOfTheTimeToLive()
    {
        var expected = TimeSpan.FromSeconds(7.5);

        Assert.Equal(expected, Timing.BeforeExpiry);
    }

    #endregion

    #region PastExpiry Property Tests

    [Fact]
    public void PastExpiry_Always_IsTheLongestEndLessHalfTheTimeToLive()
    {
        var expected = TimeSpan.FromSeconds(20);

        Assert.Equal(expected, Timing.PastExpiry);
    }

    #endregion
}
