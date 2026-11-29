// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using NCode.Coordination.Resp.Benchmarks.Measurement;

namespace NCode.Coordination.Resp.Benchmarks;

/// <summary>
/// The options a run of the benchmark reads from its command line.
/// </summary>
internal sealed class BenchmarkOptions
{
    /// <summary>
    /// The name that selects Valkey.
    /// </summary>
    public const string ValkeyServer = "valkey";

    /// <summary>
    /// The name that selects Garnet.
    /// </summary>
    public const string GarnetServer = "garnet";

    /// <summary>
    /// The help text the command prints.
    /// </summary>
    public const string Usage =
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

    /// <summary>
    /// The most callers a run accepts.
    /// </summary>
    private const int MaxConcurrency = 1024;

    /// <summary>
    /// The longest warm-up, in seconds, a run accepts.
    /// </summary>
    private const double MaxWarmupSeconds = 600;

    /// <summary>
    /// The longest measured window, in seconds, a run accepts.
    /// </summary>
    private const double MaxDurationSeconds = 3600;

    /// <summary>
    /// The smallest number of callers a run accepts.
    /// </summary>
    private const int MinConcurrency = 1;

    /// <summary>
    /// The number of callers a run uses when the command line gives none.
    /// </summary>
    private const int DefaultConcurrency = 32;

    /// <summary>
    /// The length of the warm-up, in seconds, when the command line gives none.
    /// </summary>
    private const double DefaultWarmupSeconds = 2;

    /// <summary>
    /// The length of the measured window, in seconds, when the command line gives none.
    /// </summary>
    private const double DefaultDurationSeconds = 10;

    /// <summary>
    /// The flag that sets the number of callers.
    /// </summary>
    private const string ConcurrencyFlag = "--concurrency";

    /// <summary>
    /// The flag that sets the length of the warm-up.
    /// </summary>
    private const string WarmupFlag = "--warmup";

    /// <summary>
    /// The flag that sets the length of the measured window.
    /// </summary>
    private const string DurationFlag = "--duration";

    /// <summary>
    /// The flag that selects a workload.
    /// </summary>
    private const string WorkloadFlag = "--workload";

    /// <summary>
    /// The flag that selects a server.
    /// </summary>
    private const string ServerFlag = "--server";

    /// <summary>
    /// The flag that gives the endpoint of a running Valkey.
    /// </summary>
    private const string ValkeyFlag = "--valkey";

    /// <summary>
    /// The flag that gives the endpoint of a running Garnet.
    /// </summary>
    private const string GarnetFlag = "--garnet";

    /// <summary>
    /// The flag that gives the file that receives the report.
    /// </summary>
    private const string OutputFlag = "--output";

    /// <summary>
    /// The flag that prints the help text.
    /// </summary>
    private const string HelpFlag = "--help";

    /// <summary>
    /// Reads the options from the command line.
    /// </summary>
    /// <param name="arguments">The command-line arguments.</param>
    /// <param name="options">The options, when every argument is valid.</param>
    /// <param name="error">The message that names the first invalid argument, otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when every argument is valid; otherwise, <see langword="false"/>.</returns>
    /// <remarks>
    /// The names of the workloads are not checked here; the command checks them against the workloads it has.
    /// </remarks>
    public static bool TryParse(
        IReadOnlyList<string> arguments,
        [NotNullWhen(true)] out BenchmarkOptions? options,
        [NotNullWhen(false)] out string? error
    )
    {
        var concurrency = DefaultConcurrency;
        var warmup = TimeSpan.FromSeconds(DefaultWarmupSeconds);
        var duration = TimeSpan.FromSeconds(DefaultDurationSeconds);
        var workloads = ImmutableArray.CreateBuilder<string>();
        var servers = ImmutableArray.CreateBuilder<string>();
        string? valkeyEndpoint = null;
        string? garnetEndpoint = null;
        string? output = null;
        var showHelp = false;

        options = null;
        error = null;

        for (var index = 0; index < arguments.Count; index++)
        {
            var flag = arguments[index];

            if (flag == HelpFlag)
            {
                showHelp = true;
                continue;
            }

            if (
                flag
                is not (
                    ConcurrencyFlag
                    or WarmupFlag
                    or DurationFlag
                    or WorkloadFlag
                    or ServerFlag
                    or ValkeyFlag
                    or GarnetFlag
                    or OutputFlag
                )
            )
            {
                error = string.Create(CultureInfo.InvariantCulture, $"Unknown argument '{flag}'.");
                return false;
            }

            if (index + 1 >= arguments.Count || string.IsNullOrWhiteSpace(arguments[index + 1]))
            {
                error = string.Create(CultureInfo.InvariantCulture, $"{flag} needs a value.");
                return false;
            }

            var value = arguments[++index];

            switch (flag)
            {
                case ConcurrencyFlag:
                    if (!TryParseCount(flag, value, MaxConcurrency, out concurrency, out error))
                    {
                        return false;
                    }

                    break;

                case WarmupFlag:
                    if (
                        !TryParseSeconds(
                            flag,
                            value,
                            0,
                            true,
                            MaxWarmupSeconds,
                            out warmup,
                            out error
                        )
                    )
                    {
                        return false;
                    }

                    break;

                case DurationFlag:
                    if (
                        !TryParseSeconds(
                            flag,
                            value,
                            0,
                            false,
                            MaxDurationSeconds,
                            out duration,
                            out error
                        )
                    )
                    {
                        return false;
                    }

                    break;

                case WorkloadFlag:
                    workloads.Add(value);
                    break;

                case ServerFlag:
                    if (value is not (ValkeyServer or GarnetServer))
                    {
                        error = "--server takes valkey or garnet.";
                        return false;
                    }

                    servers.Add(value);
                    break;

                case ValkeyFlag:
                    valkeyEndpoint = value;
                    break;

                case GarnetFlag:
                    garnetEndpoint = value;
                    break;

                default:
                    output = value;
                    break;
            }
        }

        options = new BenchmarkOptions
        {
            Concurrency = concurrency,
            Warmup = warmup,
            Duration = duration,
            Workloads = workloads.ToImmutable(),
            Servers = servers.ToImmutable(),
            ValkeyEndpoint = valkeyEndpoint,
            GarnetEndpoint = garnetEndpoint,
            Output = output,
            ShowHelp = showHelp,
        };
        return true;
    }

    /// <summary>
    /// Reads a whole number of callers that lies from the smallest accepted number up to a maximum.
    /// </summary>
    /// <param name="flag">The flag the value belongs to, which the error names.</param>
    /// <param name="value">The text of the value.</param>
    /// <param name="max">The largest number accepted.</param>
    /// <param name="count">The number, when the value is valid.</param>
    /// <param name="error">The message that names the flag, when the value is not valid; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the value is valid; otherwise, <see langword="false"/>.</returns>
    private static bool TryParseCount(
        string flag,
        string value,
        int max,
        out int count,
        [NotNullWhen(false)] out string? error
    )
    {
        if (
            int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out count)
            && count >= MinConcurrency
            && count <= max
        )
        {
            error = null;
            return true;
        }

        error = string.Create(
            CultureInfo.InvariantCulture,
            $"{flag} takes a whole number from {MinConcurrency} to {max}."
        );
        return false;
    }

    /// <summary>
    /// Reads a number of seconds that lies within a range.
    /// </summary>
    /// <param name="flag">The flag the value belongs to, which the error names.</param>
    /// <param name="value">The text of the value.</param>
    /// <param name="min">The lower bound of the range.</param>
    /// <param name="minIncluded">Whether the lower bound itself is accepted.</param>
    /// <param name="max">The largest number of seconds accepted.</param>
    /// <param name="seconds">The length of time, when the value is valid.</param>
    /// <param name="error">The message that names the flag, when the value is not valid; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the value is valid; otherwise, <see langword="false"/>.</returns>
    private static bool TryParseSeconds(
        string flag,
        string value,
        double min,
        bool minIncluded,
        double max,
        out TimeSpan seconds,
        [NotNullWhen(false)] out string? error
    )
    {
        seconds = TimeSpan.Zero;

        if (
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            && (minIncluded ? parsed >= min : parsed > min)
            && parsed <= max
        )
        {
            seconds = TimeSpan.FromSeconds(parsed);
            error = null;
            return true;
        }

        var bounds = minIncluded
            ? string.Create(CultureInfo.InvariantCulture, $"from {min} to {max}")
            : string.Create(CultureInfo.InvariantCulture, $"above {min} up to {max}");
        error = $"{flag} takes seconds {bounds}.";
        return false;
    }

    /// <summary>
    /// Gets the number of concurrent callers.
    /// </summary>
    public int Concurrency { get; init; } = DefaultConcurrency;

    /// <summary>
    /// Gets the length of the unmeasured warm-up.
    /// </summary>
    public TimeSpan Warmup { get; init; } = TimeSpan.FromSeconds(DefaultWarmupSeconds);

    /// <summary>
    /// Gets the length of the measured window.
    /// </summary>
    public TimeSpan Duration { get; init; } = TimeSpan.FromSeconds(DefaultDurationSeconds);

    /// <summary>
    /// Gets the names of the workloads to run, or none for all of them.
    /// </summary>
    public ImmutableArray<string> Workloads { get; init; } = [];

    /// <summary>
    /// Gets the names of the servers to run against, or none for both.
    /// </summary>
    public ImmutableArray<string> Servers { get; init; } = [];

    /// <summary>
    /// Gets the endpoint of a running Valkey, or <see langword="null"/> to start one in Docker.
    /// </summary>
    public string? ValkeyEndpoint { get; init; }

    /// <summary>
    /// Gets the endpoint of a running Garnet, or <see langword="null"/> to start one in Docker.
    /// </summary>
    public string? GarnetEndpoint { get; init; }

    /// <summary>
    /// Gets the file that receives the Markdown report, or <see langword="null"/> to print it only.
    /// </summary>
    public string? Output { get; init; }

    /// <summary>
    /// Gets a value indicating whether the command prints the help text and stops.
    /// </summary>
    public bool ShowHelp { get; init; }

    /// <summary>
    /// Gets the load settings the options describe.
    /// </summary>
    /// <returns>The callers, the warm-up and the measured window.</returns>
    public LoadSettings ToLoadSettings() => new(Concurrency, Warmup, Duration);
}
