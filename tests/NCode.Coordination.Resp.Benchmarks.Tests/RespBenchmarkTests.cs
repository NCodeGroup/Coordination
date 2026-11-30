// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using NCode.Coordination.Benchmarks;

namespace NCode.Coordination.Resp.Benchmarks.Tests;

public sealed class RespBenchmarkTests
{
    #region Provider Property Tests

    [BenchmarkServerFact]
    public async Task Provider_AgainstDocker_ReportsEveryWorkloadOnEachServer()
    {
        string[] servers = ["valkey", "garnet"];
        string[] workloads =
        [
            "occurrence",
            "record-swap",
            "record-swap-spread",
            "counter",
            "lease",
            "notification",
            "record-watch",
        ];

        var folder = Path.GetTempPath();
        var id = Guid.NewGuid();
        var path = Path.Combine(folder, $"resp-benchmark-{id:N}.md");
        try
        {
            using var output = new StringWriter(CultureInfo.InvariantCulture);

            var exitCode = await BenchmarkCommand.RunAsync(
                RespBenchmark.Provider,
                ["--warmup", "0", "--duration", "0.3", "--concurrency", "4", "--output", path],
                output,
                TestContext.Current.CancellationToken
            );

            Assert.Equal(0, exitCode);

            var report = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
            var text = output.ToString();
            Assert.EndsWith(report, text, StringComparison.Ordinal);

            foreach (var server in servers)
            {
                foreach (var workload in workloads)
                {
                    Assert.Contains($"| {server} | {workload} |", report);
                }
            }

            var lines = report.Split('\n');
            var rows = lines
                .Where(line =>
                    line.StartsWith("| valkey", StringComparison.Ordinal)
                    || line.StartsWith("| garnet", StringComparison.Ordinal)
                )
                .ToList();
            Assert.Equal(servers.Length * workloads.Length, rows.Count);

            foreach (var row in rows)
            {
                var cells = row.Split('|', StringSplitOptions.TrimEntries);
                Assert.Equal("0", cells[8]);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    #endregion
}
