// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Resp.Benchmarks.Measurement;

/// <summary>
/// What one workload's measured window produced.
/// </summary>
/// <param name="Operations">The number of operations that completed inside the window.</param>
/// <param name="Errors">The number of operations that inside the window failed with a coordination error.</param>
/// <param name="Elapsed">The length of the measured window.</param>
/// <param name="Latency">The latency percentiles of the completed operations.</param>
internal sealed record LoadResult(
    long Operations,
    long Errors,
    TimeSpan Elapsed,
    LatencyStatistics Latency
)
{
    /// <summary>
    /// Gets the completed operations per second of the measured window.
    /// </summary>
    public double Throughput => Elapsed > TimeSpan.Zero ? Operations / Elapsed.TotalSeconds : 0;
}
