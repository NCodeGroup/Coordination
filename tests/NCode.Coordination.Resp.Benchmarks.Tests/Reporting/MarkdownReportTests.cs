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
        var settings = new LoadSettings(32, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10));
        var latency = new LatencyStatistics(
            TimeSpan.FromMilliseconds(0.5),
            TimeSpan.FromMilliseconds(1),
            TimeSpan.FromMilliseconds(2.25),
            TimeSpan.FromMilliseconds(10)
        );
        var withoutSubscriber = new WorkloadResult(
            new LoadResult(2_000, 1, TimeSpan.FromSeconds(2), latency),
            null
        );
        var withSubscriber = new WorkloadResult(
            new LoadResult(2_000, 0, TimeSpan.FromSeconds(2), latency),
            new SubscriberCounts(1_500, 1_499, 1)
        );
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
