// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using NCode.Coordination.Benchmarks;

namespace NCode.Coordination.Etcd.Benchmarks.Tests;

public sealed class EtcdBenchmarkTests
{
    #region Provider Property Tests

    [BenchmarkServerFact]
    public async Task Provider_AgainstDocker_ReportsEveryWorkloadOnEachServer()
    {
        string[] servers = ["etcd-37", "etcd-35"];
        string[] workloads =
        [
            "occurrence",
            "record-swap",
            "record-swap-spread",
            "counter",
            "lease",
            "notification",
            "record-watch",
            "record-watch-spread",
        ];

        var folder = Path.GetTempPath();
        var id = Guid.NewGuid();
        var path = Path.Combine(folder, $"etcd-benchmark-{id:N}.md");
        try
        {
            using var output = new StringWriter(CultureInfo.InvariantCulture);

            var exitCode = await BenchmarkCommand.RunAsync(
                EtcdBenchmark.Provider,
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
                    servers.Any(server =>
                        line.StartsWith($"| {server} |", StringComparison.Ordinal)
                    )
                )
                .ToList();
            Assert.Equal(servers.Length * workloads.Length, rows.Count);

            foreach (var row in rows)
            {
                var cells = row.Split('|', StringSplitOptions.TrimEntries);

                // The writers of one counter contend for one key, so some increments fail once their attempts run
                // out (ADR-1048); every other workload runs with no error.
                if (cells[2] == "counter")
                {
                    continue;
                }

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
