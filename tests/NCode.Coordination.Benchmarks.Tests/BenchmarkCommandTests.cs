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
        BenchmarkWorkloadNames.SetAdd,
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
        string? failingServer = null,
        string? failingDisposal = null
    )
    {
        var servers = serverNames
            .Select(name => CreateServer(recorder, name, failingServer, failingDisposal))
            .ToArray();
        return new BenchmarkProvider("benchmarks/Fake", "Runs fake.", servers, workloads);
    }

    private static BenchmarkServerDefinition CreateServer(
        Recorder recorder,
        string name,
        string? failingServer,
        string? failingDisposal
    ) => new(name, "host:port", $"a running {name}", (endpoint, _) =>
        {
            recorder.Endpoints[name] = endpoint;

            if (name == failingServer)
            {
                return ValueTask.FromException<BenchmarkServer>(
                    new InvalidOperationException("The server does not start.")
                );
            }

            var resource = new FakeResource(name == failingDisposal);
            recorder.Resources[name] = resource;

            var server = new BenchmarkServer(
                coordination =>
                    coordination
                        .AddInProcessProvider()
                        .Bind(
                            new ProviderBinding(InProcessCoordinationBuilderExtensions.ProviderName)
                        ),
                resource
            );
            return ValueTask.FromResult(server);
        });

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
        var folder = Path.GetTempPath();
        var id = Guid.NewGuid();
        var path = Path.Combine(folder, $"benchmark-{id:N}.md");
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

            var subscribedWorkloads = new List<string>();

            foreach (var row in rows)
            {
                var cells = row.Split('|', StringSplitOptions.TrimEntries);
                Assert.Equal("0", cells[8]);

                var delivered = cells[9];
                var resyncs = cells[10];
                if (delivered == "-")
                {
                    Assert.Equal("-", resyncs);
                    continue;
                }

                subscribedWorkloads.Add(cells[2]);

                var parts = delivered.Split(" of ");
                Assert.Equal(2, parts.Length);

                var deliveredCount = long.Parse(
                    parts[0],
                    NumberStyles.AllowThousands,
                    CultureInfo.InvariantCulture
                );
                var sentCount = long.Parse(
                    parts[1],
                    NumberStyles.AllowThousands,
                    CultureInfo.InvariantCulture
                );
                var resyncCount = long.Parse(
                    resyncs,
                    NumberStyles.AllowThousands,
                    CultureInfo.InvariantCulture
                );

                Assert.True(deliveredCount > 0, $"{cells[2]} delivered nothing.");
                if (resyncCount == 0)
                {
                    Assert.Equal(sentCount, deliveredCount);
                }
            }

            string[] expectedSubscribedWorkloads =
            [
                BenchmarkWorkloadNames.Notification,
                BenchmarkWorkloadNames.RecordWatch,
                BenchmarkWorkloadNames.RecordWatchSpread,
            ];
            var expectedOrdered = expectedSubscribedWorkloads.Order(StringComparer.Ordinal);
            var actualOrdered = subscribedWorkloads.Order(StringComparer.Ordinal);
            Assert.Equal(expectedOrdered, actualOrdered);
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

        var alphaStarted = recorder.Endpoints.ContainsKey("alpha");
        var betaStarted = recorder.Endpoints.ContainsKey("beta");

        Assert.Equal(0, exitCode);
        Assert.False(alphaStarted);
        Assert.True(betaStarted);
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

        var betaStarted = recorder.Resources.ContainsKey("beta");

        Assert.Equal(1, recorder.Resources["alpha"].Disposals);
        Assert.False(betaStarted);
    }

    [Fact]
    public async Task RunAsync_DisposeFails_DisposesEveryOtherServer()
    {
        var recorder = new Recorder();
        var provider = CreateProvider(
            recorder,
            ["alpha", "beta"],
            [BenchmarkWorkloadNames.Counter],
            failingDisposal: "alpha"
        );
        using var output = new StringWriter(CultureInfo.InvariantCulture);

        await Assert.ThrowsAsync<AggregateException>(async () =>
            await BenchmarkCommand.RunAsync(
                provider,
                CounterRunArguments,
                output,
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(1, recorder.Resources["alpha"].Disposals);
        Assert.Equal(1, recorder.Resources["beta"].Disposals);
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

    private sealed class FakeResource(bool failsToDispose) : IAsyncDisposable
    {
        public int Disposals { get; private set; }

        public ValueTask DisposeAsync()
        {
            Disposals++;
            return failsToDispose
                ? ValueTask.FromException(
                    new InvalidOperationException("The resource does not stop.")
                )
                : ValueTask.CompletedTask;
        }
    }
}
