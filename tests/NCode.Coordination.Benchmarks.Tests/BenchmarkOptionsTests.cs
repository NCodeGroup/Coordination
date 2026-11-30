// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Benchmarks.Tests;

public sealed class BenchmarkOptionsTests
{
    private static readonly string[] AlphaBeta = ["alpha", "beta"];

    #region TryParse Tests

    [Fact]
    public void TryParse_NoArguments_ReturnsDefaults()
    {
        var defaultWarmup = TimeSpan.FromSeconds(2);
        var defaultDuration = TimeSpan.FromSeconds(10);

        var parsed = BenchmarkOptions.TryParse([], AlphaBeta, out var options, out var error);

        Assert.True(parsed);
        Assert.Null(error);
        Assert.NotNull(options);
        Assert.Equal(32, options.Concurrency);
        Assert.Equal(defaultWarmup, options.Warmup);
        Assert.Equal(defaultDuration, options.Duration);
        Assert.Empty(options.Workloads);
        Assert.Empty(options.Servers);
        Assert.Empty(options.Endpoints);
        Assert.Null(options.Output);
        Assert.False(options.ShowHelp);

        var settings = options.ToLoadSettings();
        Assert.Equal(32, settings.Concurrency);
        Assert.Equal(defaultWarmup, settings.Warmup);
        Assert.Equal(defaultDuration, settings.Duration);
    }

    [Fact]
    public void TryParse_EveryOption_ReadsEachValue()
    {
        string[] arguments =
        [
            "--concurrency",
            "8",
            "--warmup",
            "0.5",
            "--duration",
            "3",
            "--workload",
            "counter",
            "--workload",
            "lease",
            "--server",
            "beta",
            "--server",
            "alpha",
            "--alpha",
            "localhost:6379",
            "--beta",
            "localhost:3278",
            "--output",
            "report.md",
        ];

        var parsed = BenchmarkOptions.TryParse(
            arguments,
            AlphaBeta,
            out var options,
            out var error
        );
        var expectedWarmup = TimeSpan.FromSeconds(0.5);
        var expectedDuration = TimeSpan.FromSeconds(3);

        Assert.True(parsed);
        Assert.Null(error);
        Assert.NotNull(options);
        Assert.Equal(8, options.Concurrency);
        Assert.Equal(expectedWarmup, options.Warmup);
        Assert.Equal(expectedDuration, options.Duration);
        Assert.Equal<string>(["counter", "lease"], options.Workloads);
        Assert.Equal<string>(["beta", "alpha"], options.Servers);
        Assert.Equal(2, options.Endpoints.Count);
        Assert.Equal("localhost:6379", options.Endpoints["alpha"]);
        Assert.Equal("localhost:3278", options.Endpoints["beta"]);
        Assert.Equal("report.md", options.Output);
        Assert.False(options.ShowHelp);
    }

    [Fact]
    public void TryParse_EndpointFlagTwice_LastOneWins()
    {
        var parsed = BenchmarkOptions.TryParse(
            ["--alpha", "first:1", "--alpha", "second:2"],
            AlphaBeta,
            out var options,
            out var error
        );

        Assert.True(parsed);
        Assert.Null(error);
        Assert.NotNull(options);
        Assert.Equal("second:2", options.Endpoints["alpha"]);
    }

    [Fact]
    public void TryParse_Help_SetsShowHelp()
    {
        var parsed = BenchmarkOptions.TryParse(
            ["--help"],
            AlphaBeta,
            out var options,
            out var error
        );

        Assert.True(parsed);
        Assert.Null(error);
        Assert.NotNull(options);
        Assert.True(options.ShowHelp);
    }

    [Theory]
    [InlineData("--concurrency", "1024", 1024)]
    [InlineData("--warmup", "0", 0)]
    [InlineData("--warmup", "600", 600)]
    [InlineData("--duration", "3600", 3600)]
    public void TryParse_LimitValue_ReadsTheLimit(string flag, string value, double expected)
    {
        var parsed = BenchmarkOptions.TryParse(
            [flag, value],
            AlphaBeta,
            out var options,
            out var error
        );

        Assert.True(parsed);
        Assert.Null(error);
        Assert.NotNull(options);

        var actual = flag switch
        {
            "--concurrency" => options.Concurrency,
            "--warmup" => options.Warmup.TotalSeconds,
            _ => options.Duration.TotalSeconds,
        };

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("--concurrency", "0", "--concurrency takes a whole number from 1 to 1024.")]
    [InlineData("--concurrency", "1025", "--concurrency takes a whole number from 1 to 1024.")]
    [InlineData("--concurrency", "x", "--concurrency takes a whole number from 1 to 1024.")]
    [InlineData("--warmup", "-1", "--warmup takes seconds from 0 to 600.")]
    [InlineData("--warmup", "601", "--warmup takes seconds from 0 to 600.")]
    [InlineData("--duration", "0", "--duration takes seconds above 0 up to 3600.")]
    [InlineData("--duration", "3601", "--duration takes seconds above 0 up to 3600.")]
    [InlineData("--duration", " ", "--duration needs a value.")]
    [InlineData("--server", "redis", "--server takes alpha or beta.")]
    public void TryParse_InvalidValue_ReturnsError(string flag, string value, string expected)
    {
        var parsed = BenchmarkOptions.TryParse(
            [flag, value],
            AlphaBeta,
            out var options,
            out var error
        );

        Assert.False(parsed);
        Assert.Null(options);
        Assert.Equal(expected, error);
    }

    [Fact]
    public void TryParse_ThreeServers_NamesEachInTheError()
    {
        string[] serverNames = ["a", "b", "c"];

        var parsed = BenchmarkOptions.TryParse(
            ["--server", "d"],
            serverNames,
            out var options,
            out var error
        );

        Assert.False(parsed);
        Assert.Null(options);
        Assert.Equal("--server takes a, b or c.", error);
    }

    [Fact]
    public void TryParse_MissingValue_ReturnsError()
    {
        var parsed = BenchmarkOptions.TryParse(
            ["--duration"],
            AlphaBeta,
            out var options,
            out var error
        );

        Assert.False(parsed);
        Assert.Null(options);
        Assert.Equal("--duration needs a value.", error);
    }

    [Fact]
    public void TryParse_UnknownArgument_ReturnsError()
    {
        var parsed = BenchmarkOptions.TryParse(
            ["--fast"],
            AlphaBeta,
            out var options,
            out var error
        );

        Assert.False(parsed);
        Assert.Null(options);
        Assert.Equal("Unknown argument '--fast'.", error);
    }

    [Fact]
    public void TryParse_UnknownServerFlag_ReturnsError()
    {
        var parsed = BenchmarkOptions.TryParse(
            ["--gamma", "x"],
            AlphaBeta,
            out var options,
            out var error
        );

        Assert.False(parsed);
        Assert.Null(options);
        Assert.Equal("Unknown argument '--gamma'.", error);
    }

    [Fact]
    public void TryParse_EndpointOfServerLeftOut_ReturnsError()
    {
        var parsed = BenchmarkOptions.TryParse(
            ["--alpha", "host:1", "--server", "beta"],
            AlphaBeta,
            out var options,
            out var error
        );

        Assert.False(parsed);
        Assert.Null(options);
        Assert.Equal("--alpha names a server that --server leaves out.", error);
    }

    [Fact]
    public void TryParse_EndpointOfServerSelected_ReturnsTrue()
    {
        var parsed = BenchmarkOptions.TryParse(
            ["--alpha", "host:1", "--server", "alpha"],
            AlphaBeta,
            out var options,
            out var error
        );

        Assert.True(parsed);
        Assert.Null(error);
        Assert.NotNull(options);
        Assert.Equal("host:1", options.Endpoints["alpha"]);
    }

    [Fact]
    public void TryParse_UnknownServerOfOne_NamesTheOne()
    {
        string[] serverNames = ["alpha"];

        var parsed = BenchmarkOptions.TryParse(
            ["--server", "beta"],
            serverNames,
            out var options,
            out var error
        );

        Assert.False(parsed);
        Assert.Null(options);
        Assert.Equal("--server takes alpha.", error);
    }

    #endregion

    #region FormatUsage Tests

    [Fact]
    public void FormatUsage_Provider_WritesEveryOption()
    {
        var alpha = TestServers.CreateUnstartable("alpha", "host:port", "a running Alpha");
        var beta = TestServers.CreateUnstartable("beta");
        var provider = new BenchmarkProvider(
            "benchmarks/Fake",
            "Runs fake.",
            [alpha, beta],
            [BenchmarkWorkloadNames.Counter, BenchmarkWorkloadNames.Lease]
        );
        const string expected =
            "Usage: dotnet run -c Release --project benchmarks/Fake -- [options]\n"
            + "\n"
            + "Runs fake.\n"
            + "\n"
            + "  --concurrency <n>        callers, 1 to 1024, default 32\n"
            + "  --warmup <seconds>       0 to 600, default 2\n"
            + "  --duration <seconds>     above 0 up to 3600, default 10\n"
            + "  --workload <name>        repeatable: counter, lease\n"
            + "  --server <name>          repeatable: alpha, beta\n"
            + "  --alpha <host:port>      a running Alpha\n"
            + "  --beta <host:port>       a running server\n"
            + "  --output <file>          writes the Markdown report to the file\n"
            + "  --help                   prints this text\n";

        var usage = BenchmarkOptions.FormatUsage(provider);

        Assert.Equal(expected, usage);
        Assert.Contains(
            "  --alpha <host:port>      a running Alpha\n",
            usage,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void FormatUsage_LongFlag_AlignsEveryDescription()
    {
        var server = TestServers.CreateUnstartable("postgresql-19", "connection-string");
        var provider = new BenchmarkProvider(
            "benchmarks/Fake",
            "Runs fake.",
            [server],
            [BenchmarkWorkloadNames.Counter]
        );
        const string expected =
            "Usage: dotnet run -c Release --project benchmarks/Fake -- [options]\n"
            + "\n"
            + "Runs fake.\n"
            + "\n"
            + "  --concurrency <n>                   callers, 1 to 1024, default 32\n"
            + "  --warmup <seconds>                  0 to 600, default 2\n"
            + "  --duration <seconds>                above 0 up to 3600, default 10\n"
            + "  --workload <name>                   repeatable: counter\n"
            + "  --server <name>                     repeatable: postgresql-19\n"
            + "  --postgresql-19 <connection-string> a running server\n"
            + "  --output <file>                     writes the Markdown report to the file\n"
            + "  --help                              prints this text\n";

        var usage = BenchmarkOptions.FormatUsage(provider);

        Assert.Equal(expected, usage);
    }

    #endregion
}
