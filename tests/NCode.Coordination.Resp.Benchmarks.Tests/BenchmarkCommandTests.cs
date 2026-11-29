// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;

namespace NCode.Coordination.Resp.Benchmarks.Tests;

public sealed class BenchmarkCommandTests
{
    private const string ServersVariable = "NCODE_COORDINATION_RESP_SERVERS";

    #region RunAsync Tests

    [Fact]
    public async Task RunAsync_Help_WritesUsageAndReturnsZero()
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);

        var exitCode = await BenchmarkCommand.RunAsync(
            ["--help"],
            output,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(0, exitCode);
        Assert.Equal(BenchmarkOptions.Usage, output.ToString());
    }

    [Fact]
    public async Task RunAsync_UnknownArgument_WritesTheErrorAndReturnsTwo()
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);

        var exitCode = await BenchmarkCommand.RunAsync(
            ["--fast"],
            output,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(2, exitCode);
        Assert.Contains("--fast", output.ToString());
        Assert.Contains(BenchmarkOptions.Usage, output.ToString());
    }

    [Fact]
    public async Task RunAsync_UnknownWorkload_WritesTheErrorAndReturnsTwo()
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);

        var exitCode = await BenchmarkCommand.RunAsync(
            ["--workload", "nope"],
            output,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(2, exitCode);
        Assert.Contains("Unknown workload 'nope'.", output.ToString());
        Assert.Contains(BenchmarkOptions.Usage, output.ToString());
    }

    [Fact]
    public async Task RunAsync_AgainstDocker_ReportsEveryWorkloadOnEachServer()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable(ServersVariable) == "docker",
            $"Set {ServersVariable}=docker to run the benchmark against Valkey and Garnet in Docker."
        );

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

        var path = Path.Combine(Path.GetTempPath(), $"resp-benchmark-{Guid.NewGuid():N}.md");
        try
        {
            using var output = new StringWriter(CultureInfo.InvariantCulture);

            var exitCode = await BenchmarkCommand.RunAsync(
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

            var rows = report
                .Split('\n')
                .Where(line => line.StartsWith("| valkey", StringComparison.Ordinal))
                .Concat(
                    report
                        .Split('\n')
                        .Where(line => line.StartsWith("| garnet", StringComparison.Ordinal))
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
