// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Resp.Benchmarks.Tests;

public sealed class BenchmarkOptionsTests
{
    #region TryParse Tests

    [Fact]
    public void TryParse_NoArguments_ReturnsDefaults()
    {
        var defaultWarmup = TimeSpan.FromSeconds(2);
        var defaultDuration = TimeSpan.FromSeconds(10);

        var parsed = BenchmarkOptions.TryParse([], out var options, out var error);

        Assert.True(parsed);
        Assert.Null(error);
        Assert.NotNull(options);
        Assert.Equal(32, options.Concurrency);
        Assert.Equal(defaultWarmup, options.Warmup);
        Assert.Equal(defaultDuration, options.Duration);
        Assert.Empty(options.Workloads);
        Assert.Empty(options.Servers);
        Assert.Null(options.ValkeyEndpoint);
        Assert.Null(options.GarnetEndpoint);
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
            "garnet",
            "--server",
            "valkey",
            "--valkey",
            "localhost:6379",
            "--garnet",
            "localhost:3278",
            "--output",
            "report.md",
        ];

        var parsed = BenchmarkOptions.TryParse(arguments, out var options, out var error);
        var expectedWarmup = TimeSpan.FromSeconds(0.5);
        var expectedDuration = TimeSpan.FromSeconds(3);

        Assert.True(parsed);
        Assert.Null(error);
        Assert.NotNull(options);
        Assert.Equal(8, options.Concurrency);
        Assert.Equal(expectedWarmup, options.Warmup);
        Assert.Equal(expectedDuration, options.Duration);
        Assert.Equal<string>(["counter", "lease"], options.Workloads);
        Assert.Equal<string>(["garnet", "valkey"], options.Servers);
        Assert.Equal("localhost:6379", options.ValkeyEndpoint);
        Assert.Equal("localhost:3278", options.GarnetEndpoint);
        Assert.Equal("report.md", options.Output);
        Assert.False(options.ShowHelp);
    }

    [Fact]
    public void TryParse_Help_SetsShowHelp()
    {
        var parsed = BenchmarkOptions.TryParse(["--help"], out var options, out var error);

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
        var parsed = BenchmarkOptions.TryParse([flag, value], out var options, out var error);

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
    [InlineData("--server", "redis", "--server takes valkey or garnet.")]
    public void TryParse_InvalidValue_ReturnsError(string flag, string value, string expected)
    {
        var parsed = BenchmarkOptions.TryParse([flag, value], out var options, out var error);

        Assert.False(parsed);
        Assert.Null(options);
        Assert.Equal(expected, error);
    }

    [Fact]
    public void TryParse_MissingValue_ReturnsError()
    {
        var parsed = BenchmarkOptions.TryParse(["--duration"], out var options, out var error);

        Assert.False(parsed);
        Assert.Null(options);
        Assert.Equal("--duration needs a value.", error);
    }

    [Fact]
    public void TryParse_UnknownArgument_ReturnsError()
    {
        var parsed = BenchmarkOptions.TryParse(["--fast"], out var options, out var error);

        Assert.False(parsed);
        Assert.Null(options);
        Assert.Equal("Unknown argument '--fast'.", error);
    }

    #endregion
}
