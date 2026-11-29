// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;

namespace NCode.Coordination.Resp.Benchmarks.Measurement;

/// <summary>
/// The latency percentiles of the operations a workload completed, by the nearest-rank method.
/// </summary>
/// <param name="P50">The median latency.</param>
/// <param name="P90">The latency that 90 percent of the operations did not exceed.</param>
/// <param name="P99">The latency that 99 percent of the operations did not exceed.</param>
/// <param name="Max">The longest latency.</param>
internal sealed record LatencyStatistics(TimeSpan P50, TimeSpan P90, TimeSpan P99, TimeSpan Max)
{
    /// <summary>
    /// The number of per-mille steps in the whole range, which turns a percentile in thousandths into a rank.
    /// </summary>
    private const int PerMilleScale = 1000;

    /// <summary>
    /// The median's rank, in thousandths.
    /// </summary>
    private const int P50PerMille = 500;

    /// <summary>
    /// The 90th percentile's rank, in thousandths.
    /// </summary>
    private const int P90PerMille = 900;

    /// <summary>
    /// The 99th percentile's rank, in thousandths.
    /// </summary>
    private const int P99PerMille = 990;

    /// <summary>
    /// Gets the statistics of no operations, every latency zero.
    /// </summary>
    public static LatencyStatistics Empty { get; } =
        new(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero);

    /// <summary>
    /// Computes the statistics of the elapsed times of a set of operations.
    /// </summary>
    /// <param name="elapsedTicks">The elapsed time of each operation, in <see cref="Stopwatch"/> ticks.</param>
    /// <returns>The statistics, or <see cref="Empty"/> when there are no operations.</returns>
    public static LatencyStatistics FromTicks(IReadOnlyCollection<long> elapsedTicks)
    {
        if (elapsedTicks.Count == 0)
        {
            return Empty;
        }

        long[] sorted = [.. elapsedTicks];
        Array.Sort(sorted);

        var p50Ticks = Percentile(sorted, P50PerMille);
        var p90Ticks = Percentile(sorted, P90PerMille);
        var p99Ticks = Percentile(sorted, P99PerMille);
        var maxTicks = sorted[^1];

        var p50 = Stopwatch.GetElapsedTime(0, p50Ticks);
        var p90 = Stopwatch.GetElapsedTime(0, p90Ticks);
        var p99 = Stopwatch.GetElapsedTime(0, p99Ticks);
        var max = Stopwatch.GetElapsedTime(0, maxTicks);

        return new LatencyStatistics(p50, p90, p99, max);
    }

    /// <summary>
    /// Picks the value at a percentile, given in per-mille, of values already sorted ascending.
    /// </summary>
    /// <param name="sorted">The values, sorted ascending and not empty.</param>
    /// <param name="perMille">The percentile in thousandths, such as 990 for the 99th percentile.</param>
    /// <returns>The smallest value that at least that share of the values do not exceed.</returns>
    private static long Percentile(long[] sorted, int perMille)
    {
        var rank = (int)((perMille * (long)sorted.Length + PerMilleScale - 1) / PerMilleScale);
        return sorted[Math.Clamp(rank - 1, 0, sorted.Length - 1)];
    }
}
