// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using NCode.Coordination.Benchmarks;

namespace NCode.Coordination.Consul.Benchmarks.Tests;

public sealed class ConsulBenchmarkTests
{
    #region Provider Property Tests

    [BenchmarkServerFact]
    public async Task Provider_AgainstDocker_ReportsEveryWorkloadOnEachServerWithZeroErrorsExceptWhereWritesContend()
    {
        string[] servers = ["consul-21", "consul-20"];
        string[] workloads =
        [
            "occurrence",
            "record-swap",
            "record-swap-spread",
            "counter",
            "counter-hosts",
            "lease",
            "notification",
            "record-watch",
            "record-watch-spread",
            "set-add",
            "set-add-hosts",
        ];

        // The writes to one hot key that Consul's loop of a read and a check-and-set can exhaust, which ADR-1064 gives
        // a shared transaction per provider instance that the provider doesn't have yet.
        string[] contended = ["counter", "counter-hosts", "notification"];

        var folder = Path.GetTempPath();
        var id = Guid.NewGuid();
        var path = Path.Combine(folder, $"consul-benchmark-{id:N}.md");
        try
        {
            using var output = new StringWriter(CultureInfo.InvariantCulture);

            var exitCode = await BenchmarkCommand.RunAsync(
                ConsulBenchmark.Provider,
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
            var expectedRowCount = servers.Length * workloads.Length;
            Assert.Equal(expectedRowCount, rows.Count);

            foreach (var row in rows)
            {
                var cells = row.Split('|', StringSplitOptions.TrimEntries);
                if (!contended.Contains(cells[2]))
                {
                    Assert.Equal("0", cells[8]);
                    continue;
                }

                // A contended row's Errors cell is a count, which parsing it checks, and its operations completed.
                _ = long.Parse(cells[8], NumberStyles.AllowThousands, CultureInfo.InvariantCulture);
                var rate = double.Parse(
                    cells[3],
                    NumberStyles.AllowThousands,
                    CultureInfo.InvariantCulture
                );
                Assert.True(rate > 0, $"{cells[2]} completed nothing.");
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    #endregion
}
