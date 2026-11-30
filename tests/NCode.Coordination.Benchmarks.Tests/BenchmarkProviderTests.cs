// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Benchmarks.Tests;

public sealed class BenchmarkProviderTests
{
    private static BenchmarkServerDefinition CreateServer(string name) =>
        new(name, "host:port", "a running server", (_, _) =>
            ValueTask.FromException<BenchmarkServer>(
                new InvalidOperationException("Nothing starts a server in these tests.")
            )
        );

    #region Constructor Tests

    [Fact]
    public void Constructor_NoServer_Throws()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            new BenchmarkProvider(
                "benchmarks/Fake",
                "Runs fake.",
                [],
                [BenchmarkWorkloadNames.Counter]
            )
        );

        Assert.StartsWith("A benchmark runs against at least one server.", exception.Message);
        Assert.Equal("servers", exception.ParamName);
    }

    [Theory]
    [InlineData("Alpha")]
    [InlineData("-a")]
    [InlineData("a-")]
    [InlineData("a--b")]
    [InlineData("a b")]
    public void Constructor_InvalidServerName_Throws(string name)
    {
        var server = CreateServer(name);

        var exception = Assert.Throws<ArgumentException>(() =>
            new BenchmarkProvider(
                "benchmarks/Fake",
                "Runs fake.",
                [server],
                [BenchmarkWorkloadNames.Counter]
            )
        );

        Assert.StartsWith(
            $"The server name '{name}' must be lowercase letters and digits, in words joined by single hyphens.",
            exception.Message
        );
        Assert.Equal("servers", exception.ParamName);
    }

    [Fact]
    public void Constructor_ServerNamedAsOwnFlag_Throws()
    {
        var server = CreateServer("output");

        var exception = Assert.Throws<ArgumentException>(() =>
            new BenchmarkProvider(
                "benchmarks/Fake",
                "Runs fake.",
                [server],
                [BenchmarkWorkloadNames.Counter]
            )
        );

        Assert.StartsWith(
            "The server name 'output' is a flag the benchmark reads itself.",
            exception.Message
        );
        Assert.Equal("servers", exception.ParamName);
    }

    [Fact]
    public void Constructor_ServerNameUsedTwice_Throws()
    {
        var first = CreateServer("alpha");
        var second = CreateServer("alpha");

        var exception = Assert.Throws<ArgumentException>(() =>
            new BenchmarkProvider(
                "benchmarks/Fake",
                "Runs fake.",
                [first, second],
                [BenchmarkWorkloadNames.Counter]
            )
        );

        Assert.StartsWith("The server name 'alpha' is used twice.", exception.Message);
        Assert.Equal("servers", exception.ParamName);
    }

    [Fact]
    public void Constructor_NoWorkload_Throws()
    {
        var server = CreateServer("alpha");

        var exception = Assert.Throws<ArgumentException>(() =>
            new BenchmarkProvider("benchmarks/Fake", "Runs fake.", [server], [])
        );

        Assert.StartsWith("A benchmark runs at least one workload.", exception.Message);
        Assert.Equal("workloads", exception.ParamName);
    }

    [Fact]
    public void Constructor_WorkloadNamedTwice_Throws()
    {
        var server = CreateServer("alpha");

        var exception = Assert.Throws<ArgumentException>(() =>
            new BenchmarkProvider(
                "benchmarks/Fake",
                "Runs fake.",
                [server],
                [BenchmarkWorkloadNames.Counter, BenchmarkWorkloadNames.Counter]
            )
        );

        Assert.StartsWith("The workload 'counter' is named twice.", exception.Message);
        Assert.Equal("workloads", exception.ParamName);
    }

    [Fact]
    public void Constructor_UnknownWorkload_Throws()
    {
        var server = CreateServer("alpha");

        var exception = Assert.Throws<ArgumentException>(() =>
            new BenchmarkProvider("benchmarks/Fake", "Runs fake.", [server], ["nothing"])
        );

        Assert.StartsWith("The workload 'nothing' is not one the harness has.", exception.Message);
        Assert.Equal("workloads", exception.ParamName);
    }

    [Fact]
    public void Constructor_Valid_KeepsWorkloadsInOrder()
    {
        var server = CreateServer("alpha");
        var provider = new BenchmarkProvider(
            "benchmarks/Fake",
            "Runs fake.",
            [server],
            [BenchmarkWorkloadNames.Lease, BenchmarkWorkloadNames.Counter]
        );

        var names = provider.ResolvedWorkloads.Select(x => x.Name).ToArray();

        Assert.Equal<string>(["lease", "counter"], provider.Workloads);
        Assert.Equal<string>(["lease", "counter"], names);
    }

    #endregion
}
