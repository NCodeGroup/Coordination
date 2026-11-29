// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using NCode.Coordination.Resp.Benchmarks.Measurement;

namespace NCode.Coordination.Resp.Benchmarks.Tests.Measurement;

public sealed class LatencyStatisticsTests
{
    #region FromTicks Tests

    [Fact]
    public void FromTicks_Empty_ReturnsZeros()
    {
        var statistics = LatencyStatistics.FromTicks([]);

        Assert.Same(LatencyStatistics.Empty, statistics);
        Assert.Equal(TimeSpan.Zero, statistics.P50);
        Assert.Equal(TimeSpan.Zero, statistics.P90);
        Assert.Equal(TimeSpan.Zero, statistics.P99);
        Assert.Equal(TimeSpan.Zero, statistics.Max);
    }

    [Fact]
    public void FromTicks_OneHundredValues_ReturnsNearestRanks()
    {
        var ticks = Enumerable.Range(1, 100).Select(value => (long)(101 - value)).ToArray();

        var statistics = LatencyStatistics.FromTicks(ticks);

        Assert.Equal(Stopwatch.GetElapsedTime(0, 50), statistics.P50);
        Assert.Equal(Stopwatch.GetElapsedTime(0, 90), statistics.P90);
        Assert.Equal(Stopwatch.GetElapsedTime(0, 99), statistics.P99);
        Assert.Equal(Stopwatch.GetElapsedTime(0, 100), statistics.Max);
    }

    [Fact]
    public void FromTicks_OneValue_ReturnsItForEveryPercentile()
    {
        var expected = Stopwatch.GetElapsedTime(0, 7);

        var statistics = LatencyStatistics.FromTicks([7L]);

        Assert.Equal(expected, statistics.P50);
        Assert.Equal(expected, statistics.P90);
        Assert.Equal(expected, statistics.P99);
        Assert.Equal(expected, statistics.Max);
    }

    #endregion
}
