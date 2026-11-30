// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;

namespace NCode.Coordination.Benchmarks.Tests;

public sealed class BenchmarkCommandTests
{
    private static readonly string[] AllWorkloads =
    [
        BenchmarkWorkloadNames.Occurrence,
        BenchmarkWorkloadNames.RecordSwap,
        BenchmarkWorkloadNames.RecordSwapSpread,
        BenchmarkWorkloadNames.Counter,
        BenchmarkWorkloadNames.Lease,
        BenchmarkWorkloadNames.Notification,
        BenchmarkWorkloadNames.RecordWatch,
        BenchmarkWorkloadNames.RecordWatchSpread,
    ];

    private static readonly string[] CounterRunArguments =
    [
        "--workload",
        BenchmarkWorkloadNames.Counter,
        "--warmup",
        "0",
        "--duration",
        "0.05",
        "--concurrency",
        "1",
    ];

    private static BenchmarkProvider CreateProvider(
        Recorder recorder,
        string[] serverNames,
        string[] workloads,
        string? failingServer = null
    ) =>
        new(
            "benchmarks/Fake",
            "Runs fake.",
            serverNames.Select(name => new BenchmarkServerDefinition(
                name,
                "host:port",
                $"a running {name}",
                (endpoint, _) =>
                {
                    recorder.Endpoints[name] = endpoint;

                    if (name == failingServer)
                    {
                        return ValueTask.FromException<BenchmarkServer>(
                            new InvalidOperationException("The server does not start.")
                        );
                    }

                    var resource = new FakeResource();
                    recorder.Resources[name] = resource;

                    var server = new BenchmarkServer(
                        coordination =>
                            coordination
                                .AddInProcessProvider()
                                .Bind(
                                    new ProviderBinding(
                                        InProcessCoordinationBuilderExtensions.ProviderName
                                    )
                                ),
                        resource
                    );
                    return ValueTask.FromResult(server);
                }
            )),
            workloads
        );

    #region RunAsync Tests

    [Fact]
    public async Task RunAsync_Help_WritesUsageAndReturnsZero()
    {
        var provider = CreateProvider(
            new Recorder(),
            ["alpha", "beta"],
            [BenchmarkWorkloadNames.Counter]
        );
        using var output = new StringWriter(CultureInfo.InvariantCulture);

        var exitCode = await BenchmarkCommand.RunAsync(
            provider,
            ["--help"],
            output,
            TestContext.Current.CancellationToken
        );

        var text = output.ToString();
        var usage = BenchmarkOptions.FormatUsage(provider);

        Assert.Equal(0, exitCode);
        Assert.Equal(usage, text);
    }

    [Fact]
    public async Task RunAsync_UnknownArgument_WritesTheErrorAndReturnsTwo()
    {
        var provider = CreateProvider(
            new Recorder(),
            ["alpha", "beta"],
            [BenchmarkWorkloadNames.Counter]
        );
        using var output = new StringWriter(CultureInfo.InvariantCulture);

        var exitCode = await BenchmarkCommand.RunAsync(
            provider,
            ["--fast"],
            output,
            TestContext.Current.CancellationToken
        );

        var text = output.ToString();
        var usage = BenchmarkOptions.FormatUsage(provider);

        Assert.Equal(2, exitCode);
        Assert.Contains("Unknown argument '--fast'.", text);
        Assert.Contains(usage, text);
    }

    [Fact]
    public async Task RunAsync_UnknownWorkload_WritesTheErrorAndReturnsTwo()
    {
        var provider = CreateProvider(
            new Recorder(),
            ["alpha", "beta"],
            [BenchmarkWorkloadNames.Counter]
        );
        using var output = new StringWriter(CultureInfo.InvariantCulture);

        var exitCode = await BenchmarkCommand.RunAsync(
            provider,
            ["--workload", "nope"],
            output,
            TestContext.Current.CancellationToken
        );

        var text = output.ToString();
        var usage = BenchmarkOptions.FormatUsage(provider);

        Assert.Equal(2, exitCode);
        Assert.Contains("Unknown workload 'nope'.", text);
        Assert.Contains(usage, text);
    }

    [Fact]
    public async Task RunAsync_InProcess_ReportsEveryWorkload()
    {
        const string serverName = "in-process";
        var provider = CreateProvider(new Recorder(), [serverName], AllWorkloads);
        var path = Path.Combine(Path.GetTempPath(), $"benchmark-{Guid.NewGuid():N}.md");
        try
        {
            using var output = new StringWriter(CultureInfo.InvariantCulture);

            var exitCode = await BenchmarkCommand.RunAsync(
                provider,
                ["--warmup", "0", "--duration", "0.2", "--concurrency", "2", "--output", path],
                output,
                TestContext.Current.CancellationToken
            );

            Assert.Equal(0, exitCode);

            var report = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
            var text = output.ToString();
            Assert.EndsWith(report, text, StringComparison.Ordinal);

            foreach (var workload in AllWorkloads)
            {
                Assert.Contains($"| {serverName} | {workload} |", report);
            }

            var rows = report
                .Split('\n')
                .Where(line => line.StartsWith($"| {serverName} |", StringComparison.Ordinal))
                .ToList();
            Assert.Equal(AllWorkloads.Length, rows.Count);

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

    [Fact]
    public async Task RunAsync_Endpoint_PassesItToItsServer()
    {
        var recorder = new Recorder();
        var provider = CreateProvider(
            recorder,
            ["alpha", "beta"],
            [BenchmarkWorkloadNames.Counter]
        );
        using var output = new StringWriter(CultureInfo.InvariantCulture);

        var exitCode = await BenchmarkCommand.RunAsync(
            provider,
            [.. CounterRunArguments, "--alpha", "given"],
            output,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(0, exitCode);
        Assert.Equal("given", recorder.Endpoints["alpha"]);
        Assert.Null(recorder.Endpoints["beta"]);
    }

    [Fact]
    public async Task RunAsync_ServerSelected_StartsOnlyThatServer()
    {
        var recorder = new Recorder();
        var provider = CreateProvider(
            recorder,
            ["alpha", "beta"],
            [BenchmarkWorkloadNames.Counter]
        );
        using var output = new StringWriter(CultureInfo.InvariantCulture);

        var exitCode = await BenchmarkCommand.RunAsync(
            provider,
            [.. CounterRunArguments, "--server", "beta"],
            output,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(0, exitCode);
        Assert.False(recorder.Endpoints.ContainsKey("alpha"));
        Assert.True(recorder.Endpoints.ContainsKey("beta"));
    }

    [Fact]
    public async Task RunAsync_Run_DisposesEachServersResource()
    {
        var recorder = new Recorder();
        var provider = CreateProvider(
            recorder,
            ["alpha", "beta"],
            [BenchmarkWorkloadNames.Counter]
        );
        using var output = new StringWriter(CultureInfo.InvariantCulture);

        var exitCode = await BenchmarkCommand.RunAsync(
            provider,
            CounterRunArguments,
            output,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(0, exitCode);
        Assert.Equal(2, recorder.Resources.Count);
        Assert.All(recorder.Resources.Values, resource => Assert.Equal(1, resource.Disposals));
    }

    [Fact]
    public async Task RunAsync_StartFails_DisposesTheServersStarted()
    {
        var recorder = new Recorder();
        var provider = CreateProvider(
            recorder,
            ["alpha", "beta"],
            [BenchmarkWorkloadNames.Counter],
            failingServer: "beta"
        );
        using var output = new StringWriter(CultureInfo.InvariantCulture);

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await BenchmarkCommand.RunAsync(
                provider,
                CounterRunArguments,
                output,
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(1, recorder.Resources["alpha"].Disposals);
        Assert.False(recorder.Resources.ContainsKey("beta"));
    }

    #endregion

    /// <summary>
    /// What the fake servers saw: the endpoint each was started with and the resource each returned.
    /// </summary>
    private sealed class Recorder
    {
        public Dictionary<string, string?> Endpoints { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, FakeResource> Resources { get; } = new(StringComparer.Ordinal);
    }

    private sealed class FakeResource : IAsyncDisposable
    {
        public int Disposals { get; private set; }

        public ValueTask DisposeAsync()
        {
            Disposals++;
            return ValueTask.CompletedTask;
        }
    }
}
