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
    /// <summary>
    /// The format of a length of time in seconds: up to three decimals, none when they are zero.
    /// </summary>
    private const string SecondsFormat = "0.###";

    /// <summary>
    /// The format of a length of time in milliseconds: two decimals.
    /// </summary>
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
        var settingsLine = string.Create(
            CultureInfo.InvariantCulture,
            $"Concurrency {settings.Concurrency}, warm-up {warmup} s and {duration} s measured per workload."
        );
        AppendLine(builder, settingsLine);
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
            var line = FormatRow(row);
            AppendLine(builder, line);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Formats one result as a row of the table.
    /// </summary>
    /// <param name="row">The result of one workload on one server.</param>
    /// <returns>The row, without its line ending; a dash stands for a count a workload without a subscriber lacks.</returns>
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

        var p50 = Milliseconds(latency.P50);
        var p90 = Milliseconds(latency.P90);
        var p99 = Milliseconds(latency.P99);
        var max = Milliseconds(latency.Max);

        return string.Create(
            CultureInfo.InvariantCulture,
            $"| {row.Server} | {row.Workload} | {load.Throughput:N0} | {p50} | {p90} | {p99} | {max} | {load.Errors:N0} | {delivered} | {resyncs} |"
        );
    }

    /// <summary>
    /// Formats a length of time as milliseconds.
    /// </summary>
    /// <param name="value">The length of time.</param>
    /// <returns>The milliseconds with two decimals, in the invariant culture.</returns>
    private static string Milliseconds(TimeSpan value) =>
        value.TotalMilliseconds.ToString(MillisecondsFormat, CultureInfo.InvariantCulture);

    /// <summary>
    /// Appends a line that ends in a line feed, whatever the platform.
    /// </summary>
    /// <param name="builder">The builder that receives the line.</param>
    /// <param name="line">The line, without its line ending.</param>
    private static void AppendLine(StringBuilder builder, string line) =>
        builder.Append(line).Append('\n');
}
