// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Resp.Benchmarks.Measurement;

/// <summary>
/// The span of a run in which operations count toward its results.
/// </summary>
/// <param name="From">The <see cref="System.Diagnostics.Stopwatch"/> timestamp at which the measured window opens.</param>
/// <param name="Until">The <see cref="System.Diagnostics.Stopwatch"/> timestamp at which the measured window closes.</param>
internal sealed record MeasuredWindow(long From, long Until)
{
    /// <summary>
    /// Determines whether an operation started and ended inside the window.
    /// </summary>
    /// <param name="begin">The timestamp at which the operation started.</param>
    /// <param name="end">The timestamp at which the operation ended.</param>
    /// <returns><see langword="true"/> when the operation counts; otherwise, <see langword="false"/>.</returns>
    public bool Contains(long begin, long end) => begin >= From && end <= Until;
}
