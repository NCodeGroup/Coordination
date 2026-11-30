// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using NCode.Coordination.Benchmarks;

namespace NCode.Coordination.Resp.Benchmarks.Tests;

public sealed class RespBenchmarkTests
{
    private const string ExpectedUsage =
        "Usage: dotnet run -c Release --project benchmarks/NCode.Coordination.Resp.Benchmarks -- [options]\n"
        + "\n"
        + "Runs each workload against Valkey, then Garnet, each started in Docker unless its endpoint is given.\n"
        + "\n"
        + "  --concurrency <n>        callers, 1 to 1024, default 32\n"
        + "  --warmup <seconds>       0 to 600, default 2\n"
        + "  --duration <seconds>     above 0 up to 3600, default 10\n"
        + "  --workload <name>        repeatable: occurrence, record-swap, record-swap-spread, counter, lease, notification, record-watch\n"
        + "  --server <name>          repeatable: valkey, garnet\n"
        + "  --valkey <host:port>     a running Valkey to use instead of starting one\n"
        + "  --garnet <host:port>     a running Garnet to use instead of starting one (started with --lua --lua-transaction-mode)\n"
        + "  --output <file>          writes the Markdown report to the file\n"
        + "  --help                   prints this text\n";

    #region Provider Property Tests

    [Fact]
    public async Task Provider_Help_WritesTheUsage()
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);

        var exitCode = await BenchmarkCommand.RunAsync(
            RespBenchmark.Provider,
            ["--help"],
            output,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(0, exitCode);
        Assert.Equal(ExpectedUsage, output.ToString());
    }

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
                    servers.Any(server =>
                        line.StartsWith($"| {server} |", StringComparison.Ordinal)
                    )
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
