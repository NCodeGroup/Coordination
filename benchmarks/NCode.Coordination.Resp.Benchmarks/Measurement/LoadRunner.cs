// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;

namespace NCode.Coordination.Resp.Benchmarks.Measurement;

/// <summary>
/// Drives one operation with concurrent callers in a closed loop, each starting its next call when the last returns.
/// </summary>
internal static class LoadRunner
{
    /// <summary>
    /// Runs the operation from every worker through the warm-up and the measured window, and measures the calls that
    /// start and end inside the window.
    /// </summary>
    /// <param name="settings">The number of workers, the warm-up and the measured window.</param>
    /// <param name="operation">
    /// The operation to measure, given the worker's index and that worker's iteration number, counted from zero.
    /// </param>
    /// <param name="cancellationToken">The token that stops the run.</param>
    /// <returns>The measured operations, the coordination errors, and the latency of the completed operations.</returns>
    /// <exception cref="OperationCanceledException">The token was canceled.</exception>
    /// <remarks>
    /// A <see cref="CoordinationException"/> counts as an error and the worker carries on; any other exception from
    /// the operation ends the run.
    /// </remarks>
    public static async ValueTask<LoadResult> RunAsync(
        LoadSettings settings,
        Func<int, long, CancellationToken, ValueTask> operation,
        CancellationToken cancellationToken
    )
    {
        var measureFrom = Stopwatch.GetTimestamp() + ToTimestamp(settings.Warmup);
        var measureUntil = measureFrom + ToTimestamp(settings.Duration);

        var workers = new Task<(List<long> Latencies, long Errors)>[settings.Concurrency];
        for (var index = 0; index < workers.Length; index++)
        {
            var worker = index;
            workers[index] = Task.Run(
                () =>
                    RunWorkerAsync(worker, measureFrom, measureUntil, operation, cancellationToken)
                        .AsTask(),
                cancellationToken
            );
        }

        var outcomes = await Task.WhenAll(workers);

        var count = outcomes.Sum(outcome => outcome.Latencies.Count);
        var latencies = new List<long>(count);
        var errors = 0L;
        foreach (var outcome in outcomes)
        {
            latencies.AddRange(outcome.Latencies);
            errors += outcome.Errors;
        }

        var latency = LatencyStatistics.FromTicks(latencies);
        return new LoadResult(latencies.Count, errors, settings.Duration, latency);
    }

    /// <summary>
    /// Runs one worker's loop until the measured window ends.
    /// </summary>
    /// <param name="worker">The worker's index.</param>
    /// <param name="measureFrom">The timestamp at which the measured window starts.</param>
    /// <param name="measureUntil">The timestamp at which the measured window ends.</param>
    /// <param name="operation">The operation to call.</param>
    /// <param name="cancellationToken">The token that stops the run.</param>
    /// <returns>The latency of each measured call, in ticks, and the count of measured calls that failed.</returns>
    private static async ValueTask<(List<long> Latencies, long Errors)> RunWorkerAsync(
        int worker,
        long measureFrom,
        long measureUntil,
        Func<int, long, CancellationToken, ValueTask> operation,
        CancellationToken cancellationToken
    )
    {
        var latencies = new List<long>();
        var errors = 0L;
        var iteration = 0L;

        while (Stopwatch.GetTimestamp() < measureUntil)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var begin = Stopwatch.GetTimestamp();
            var failed = false;
            try
            {
                await operation(worker, iteration, cancellationToken);
            }
            catch (CoordinationException)
            {
                failed = true;
            }

            iteration++;
            var end = Stopwatch.GetTimestamp();

            if (begin < measureFrom || end > measureUntil)
            {
                continue;
            }

            if (failed)
            {
                errors++;
            }
            else
            {
                latencies.Add(end - begin);
            }
        }

        return (latencies, errors);
    }

    /// <summary>
    /// Converts a time span to <see cref="Stopwatch"/> ticks.
    /// </summary>
    /// <param name="span">The time span.</param>
    /// <returns>The same length of time in <see cref="Stopwatch"/> ticks.</returns>
    private static long ToTimestamp(TimeSpan span) =>
        (long)(span.TotalSeconds * Stopwatch.Frequency);
}
