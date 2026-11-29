// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text;
using NCode.Coordination.Resp.Benchmarks.Measurement;

namespace NCode.Coordination.Resp.Benchmarks.Reporting;

/// <summary>
/// Formats the results of a benchmark run as Markdown.
/// </summary>
internal static class MarkdownReport
{
    private const string SecondsFormat = "0.###";
    private const string MillisecondsFormat = "F2";

    /// <summary>
    /// Formats a run's settings and results as a line of settings followed by a table with one row per result.
    /// </summary>
    /// <param name="rows">The result of each workload on each server, in the order to report them.</param>
    /// <param name="settings">The load settings the workloads ran with.</param>
    /// <returns>The Markdown, each line ending in a line feed.</returns>
    public static string Format(IReadOnlyList<BenchmarkRow> rows, LoadSettings settings)
    {
        var builder = new StringBuilder();

        var warmup = settings.Warmup.TotalSeconds.ToString(
            SecondsFormat,
            CultureInfo.InvariantCulture
        );
        var duration = settings.Duration.TotalSeconds.ToString(
            SecondsFormat,
            CultureInfo.InvariantCulture
        );
        AppendLine(
            builder,
            string.Create(
                CultureInfo.InvariantCulture,
                $"Concurrency {settings.Concurrency}, warm-up {warmup} s and {duration} s measured per workload."
            )
        );
        AppendLine(builder, string.Empty);
        AppendLine(
            builder,
            "| Server | Workload | Ops/s | p50 (ms) | p90 (ms) | p99 (ms) | Max (ms) | Errors | Delivered | Resyncs |"
        );
        AppendLine(
            builder,
            "| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |"
        );

        foreach (var row in rows)
        {
            AppendLine(builder, FormatRow(row));
        }

        return builder.ToString();
    }

    private static string FormatRow(BenchmarkRow row)
    {
        var load = row.Result.Load;
        var latency = load.Latency;
        var subscriber = row.Result.Subscriber;

        var delivered = subscriber is null
            ? "-"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{subscriber.Delivered:N0} of {subscriber.Sent:N0}"
            );
        var resyncs = subscriber is null
            ? "-"
            : string.Create(CultureInfo.InvariantCulture, $"{subscriber.Resyncs:N0}");

        return string.Create(
            CultureInfo.InvariantCulture,
            $"| {row.Server} | {row.Workload} | {load.Throughput:N0} | {Milliseconds(latency.P50)} | {Milliseconds(latency.P90)} | {Milliseconds(latency.P99)} | {Milliseconds(latency.Max)} | {load.Errors:N0} | {delivered} | {resyncs} |"
        );
    }

    private static string Milliseconds(TimeSpan value) =>
        value.TotalMilliseconds.ToString(MillisecondsFormat, CultureInfo.InvariantCulture);

    private static void AppendLine(StringBuilder builder, string line) =>
        builder.Append(line).Append('\n');
}
