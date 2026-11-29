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
    /// Gets the number of concurrent callers.
    /// </summary>
    public int Concurrency { get; init; } = 32;

    /// <summary>
    /// Gets the length of the unmeasured warm-up.
    /// </summary>
    public TimeSpan Warmup { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Gets the length of the measured window.
    /// </summary>
    public TimeSpan Duration { get; init; } = TimeSpan.FromSeconds(10);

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
        var concurrency = 32;
        var warmup = 2.0;
        var duration = 10.0;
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

            if (flag == "--help")
            {
                showHelp = true;
                continue;
            }

            if (
                flag
                is not (
                    "--concurrency"
                    or "--warmup"
                    or "--duration"
                    or "--workload"
                    or "--server"
                    or "--valkey"
                    or "--garnet"
                    or "--output"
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
                case "--concurrency":
                    if (
                        !int.TryParse(
                            value,
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out concurrency
                        ) || !(concurrency >= 1 && concurrency <= MaxConcurrency)
                    )
                    {
                        error = "--concurrency takes a whole number from 1 to 1024.";
                        return false;
                    }

                    break;

                case "--warmup":
                    if (
                        !double.TryParse(
                            value,
                            NumberStyles.Float,
                            CultureInfo.InvariantCulture,
                            out warmup
                        ) || !(warmup >= 0 && warmup <= MaxWarmupSeconds)
                    )
                    {
                        error = "--warmup takes seconds from 0 to 600.";
                        return false;
                    }

                    break;

                case "--duration":
                    if (
                        !double.TryParse(
                            value,
                            NumberStyles.Float,
                            CultureInfo.InvariantCulture,
                            out duration
                        ) || !(duration > 0 && duration <= MaxDurationSeconds)
                    )
                    {
                        error = "--duration takes seconds above 0 up to 3600.";
                        return false;
                    }

                    break;

                case "--workload":
                    workloads.Add(value);
                    break;

                case "--server":
                    if (value is not (ValkeyServer or GarnetServer))
                    {
                        error = "--server takes valkey or garnet.";
                        return false;
                    }

                    servers.Add(value);
                    break;

                case "--valkey":
                    valkeyEndpoint = value;
                    break;

                case "--garnet":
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
            Warmup = TimeSpan.FromSeconds(warmup),
            Duration = TimeSpan.FromSeconds(duration),
            Workloads = workloads.ToImmutable(),
            Servers = servers.ToImmutable(),
            ValkeyEndpoint = valkeyEndpoint,
            GarnetEndpoint = garnetEndpoint,
            Output = output,
            ShowHelp = showHelp,
        };
        return true;
    }
}
