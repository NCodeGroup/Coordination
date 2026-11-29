// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Resp.Benchmarks.Measurement;
using NCode.Coordination.Resp.Benchmarks.Reporting;

namespace NCode.Coordination.Resp.Benchmarks.Tests.Reporting;

public sealed class MarkdownReportTests
{
    #region Format Tests

    [Fact]
    public void Format_Rows_WritesTheTable()
    {
        var warmup = TimeSpan.FromSeconds(2);
        var duration = TimeSpan.FromSeconds(10);
        var settings = new LoadSettings(32, warmup, duration);
        var p50 = TimeSpan.FromMilliseconds(0.5);
        var p90 = TimeSpan.FromMilliseconds(1);
        var p99 = TimeSpan.FromMilliseconds(2.25);
        var max = TimeSpan.FromMilliseconds(10);
        var latency = new LatencyStatistics(p50, p90, p99, max);
        var elapsed = TimeSpan.FromSeconds(2);
        var failing = new LoadResult(2_000, 1, elapsed, latency);
        var clean = new LoadResult(2_000, 0, elapsed, latency);
        var counts = new SubscriberCounts(1_500, 1_499, 1);
        var withoutSubscriber = new WorkloadResult(failing, null);
        var withSubscriber = new WorkloadResult(clean, counts);
        BenchmarkRow[] rows =
        [
            new("valkey", "counter", withoutSubscriber),
            new("garnet", "notification", withSubscriber),
        ];

        var report = MarkdownReport.Format(rows, settings);

        const string expected =
            "Concurrency 32, warm-up 2 s and 10 s measured per workload.\n"
            + "\n"
            + "| Server | Workload | Ops/s | p50 (ms) | p90 (ms) | p99 (ms) | Max (ms) | Errors | Delivered | Resyncs |\n"
            + "| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |\n"
            + "| valkey | counter | 1,000 | 0.50 | 1.00 | 2.25 | 10.00 | 1 | - | - |\n"
            + "| garnet | notification | 1,000 | 0.50 | 1.00 | 2.25 | 10.00 | 0 | 1,499 of 1,500 | 1 |\n";
        Assert.Equal(expected, report);
    }

    #endregion
}
