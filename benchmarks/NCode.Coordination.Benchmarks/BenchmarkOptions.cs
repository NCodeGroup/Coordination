// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using NCode.Coordination.Benchmarks.Measurement;

namespace NCode.Coordination.Benchmarks;

/// <summary>
/// The options a run of the benchmark reads from its command line.
/// </summary>
internal sealed class BenchmarkOptions
{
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
    /// The least width of the column that holds each flag in the help text.
    /// </summary>
    private const int OptionColumnWidth = 24;

    /// <summary>
    /// The text every flag starts with.
    /// </summary>
    internal const string FlagPrefix = "--";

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
    /// The flag that gives the file that receives the report.
    /// </summary>
    private const string OutputFlag = "--output";

    /// <summary>
    /// The flag that prints the help text.
    /// </summary>
    private const string HelpFlag = "--help";

    /// <summary>
    /// Gets the flags the options read themselves.
    /// </summary>
    private static FrozenSet<string> OwnFlags { get; } =
        (
            (string[])
                [
                    ConcurrencyFlag,
                    WarmupFlag,
                    DurationFlag,
                    WorkloadFlag,
                    ServerFlag,
                    OutputFlag,
                    HelpFlag,
                ]
        ).ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// Determines whether the flag is one the options read themselves, which no server name may take.
    /// </summary>
    /// <param name="flag">The flag, with its leading dashes.</param>
    /// <returns><see langword="true"/> when the options read the flag themselves; otherwise, <see langword="false"/>.</returns>
    public static bool IsOwnFlag(string flag) => OwnFlags.Contains(flag);

    /// <summary>
    /// Formats the help text of the provider's benchmark.
    /// </summary>
    /// <param name="provider">The provider's benchmark, which gives the project, the description, the workloads and the servers.</param>
    /// <returns>The help text, each line ending with a line feed.</returns>
    public static string FormatUsage(BenchmarkProvider provider)
    {
        var builder = new StringBuilder();
        builder
            .Append("Usage: dotnet run -c Release --project ")
            .Append(provider.Project)
            .Append(" -- [options]\n")
            .Append('\n')
            .Append(provider.Description)
            .Append('\n')
            .Append('\n');

        var concurrencyHelp = string.Create(
            CultureInfo.InvariantCulture,
            $"callers, {MinConcurrency} to {MaxConcurrency}, default {DefaultConcurrency}"
        );
        var warmupHelp = string.Create(
            CultureInfo.InvariantCulture,
            $"0 to {MaxWarmupSeconds}, default {DefaultWarmupSeconds}"
        );
        var durationHelp = string.Create(
            CultureInfo.InvariantCulture,
            $"above 0 up to {MaxDurationSeconds}, default {DefaultDurationSeconds}"
        );
        var workloadNames = string.Join(", ", provider.Workloads);
        var serverNames = provider.Servers.Select(server => server.Name);
        var serverChoices = string.Join(", ", serverNames);

        List<(string Left, string Help)> options =
        [
            (ConcurrencyFlag + " <n>", concurrencyHelp),
            (WarmupFlag + " <seconds>", warmupHelp),
            (DurationFlag + " <seconds>", durationHelp),
            (WorkloadFlag + " <name>", "repeatable: " + workloadNames),
            (ServerFlag + " <name>", "repeatable: " + serverChoices),
        ];

        foreach (var server in provider.Servers)
        {
            options.Add(
                (FlagPrefix + server.Name + " <" + server.EndpointValue + ">", server.EndpointHelp)
            );
        }

        options.Add((OutputFlag + " <file>", "writes the Markdown report to the file"));
        options.Add((HelpFlag, "prints this text"));

        var longest = options.Max(option => option.Left.Length);
        var width = Math.Max(OptionColumnWidth, longest);
        foreach (var (left, help) in options)
        {
            var padded = left.PadRight(width);
            builder.Append("  ").Append(padded).Append(' ').Append(help).Append('\n');
        }

        return builder.ToString();
    }

    /// <summary>
    /// Reads the options from the command line.
    /// </summary>
    /// <param name="arguments">The command-line arguments.</param>
    /// <param name="serverNames">The names of the servers the provider's benchmark has; each is also its endpoint flag.</param>
    /// <param name="options">The options, when every argument is valid.</param>
    /// <param name="error">The message that names the first invalid argument, otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when every argument is valid; otherwise, <see langword="false"/>.</returns>
    /// <remarks>
    /// The names of the workloads are not checked here; the command checks them against the workloads it has.
    /// When the arguments select servers with <c>--server</c>, an endpoint flag of a server they leave out is
    /// refused, because no run would use its address.
    /// </remarks>
    public static bool TryParse(
        IReadOnlyList<string> arguments,
        IReadOnlyCollection<string> serverNames,
        [NotNullWhen(true)] out BenchmarkOptions? options,
        [NotNullWhen(false)] out string? error
    )
    {
        var concurrency = DefaultConcurrency;
        var warmup = TimeSpan.FromSeconds(DefaultWarmupSeconds);
        var duration = TimeSpan.FromSeconds(DefaultDurationSeconds);
        var workloads = ImmutableArray.CreateBuilder<string>();
        var servers = ImmutableArray.CreateBuilder<string>();
        var endpoints = new Dictionary<string, string>(StringComparer.Ordinal);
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
                !OwnFlags.Contains(flag)
                && !(
                    flag.StartsWith(FlagPrefix, StringComparison.Ordinal)
                    && serverNames.Contains(flag[FlagPrefix.Length..])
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
                    if (!TryParseConcurrency(value, out concurrency, out error))
                    {
                        return false;
                    }

                    break;

                case WarmupFlag:
                    if (!TryParseWarmup(value, out warmup, out error))
                    {
                        return false;
                    }

                    break;

                case DurationFlag:
                    if (!TryParseDuration(value, out duration, out error))
                    {
                        return false;
                    }

                    break;

                case WorkloadFlag:
                    workloads.Add(value);
                    break;

                case ServerFlag:
                    if (!serverNames.Contains(value))
                    {
                        error = string.Create(
                            CultureInfo.InvariantCulture,
                            $"{ServerFlag} takes {FormatChoices(serverNames)}."
                        );
                        return false;
                    }

                    servers.Add(value);
                    break;

                case OutputFlag:
                    output = value;
                    break;

                default:
                    endpoints[flag[FlagPrefix.Length..]] = value;
                    break;
            }
        }

        if (servers.Count > 0)
        {
            foreach (var name in endpoints.Keys)
            {
                if (!servers.Contains(name))
                {
                    error = string.Create(
                        CultureInfo.InvariantCulture,
                        $"{FlagPrefix}{name} names a server that {ServerFlag} leaves out."
                    );
                    return false;
                }
            }
        }

        options = new BenchmarkOptions
        {
            Concurrency = concurrency,
            Warmup = warmup,
            Duration = duration,
            Workloads = workloads.ToImmutable(),
            Servers = servers.ToImmutable(),
            Endpoints = endpoints.ToFrozenDictionary(StringComparer.Ordinal),
            Output = output,
            ShowHelp = showHelp,
        };
        return true;
    }

    /// <summary>
    /// Formats the names a flag accepts as a choice.
    /// </summary>
    /// <param name="names">The names, in the order the provider lists them.</param>
    /// <returns>The one name alone; otherwise every name but the last joined with commas, then "or" and the last.</returns>
    private static string FormatChoices(IReadOnlyCollection<string> names)
    {
        var list = names.ToArray();
        return list.Length switch
        {
            0 => string.Empty,
            1 => list[0],
            _ => string.Join(", ", list[..^1]) + " or " + list[^1],
        };
    }

    /// <summary>
    /// Reads the number of callers, a whole number from the smallest accepted number up to the largest.
    /// </summary>
    /// <param name="value">The text of the value.</param>
    /// <param name="concurrency">The number of callers, when the value is valid.</param>
    /// <param name="error">The message that names the flag, when the value is not valid; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the value is valid; otherwise, <see langword="false"/>.</returns>
    private static bool TryParseConcurrency(
        string value,
        out int concurrency,
        [NotNullWhen(false)] out string? error
    )
    {
        if (
            int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            && parsed >= MinConcurrency
            && parsed <= MaxConcurrency
        )
        {
            concurrency = parsed;
            error = null;
            return true;
        }

        concurrency = 0;
        error = string.Create(
            CultureInfo.InvariantCulture,
            $"{ConcurrencyFlag} takes a whole number from {MinConcurrency} to {MaxConcurrency}."
        );
        return false;
    }

    /// <summary>
    /// Reads the length of the warm-up, from 0 seconds up to the longest accepted.
    /// </summary>
    /// <param name="value">The text of the value.</param>
    /// <param name="warmup">The length of the warm-up, when the value is valid.</param>
    /// <param name="error">The message that names the flag, when the value is not valid; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the value is valid; otherwise, <see langword="false"/>.</returns>
    private static bool TryParseWarmup(
        string value,
        out TimeSpan warmup,
        [NotNullWhen(false)] out string? error
    )
    {
        if (TryParseSeconds(value, out var seconds) && seconds >= 0 && seconds <= MaxWarmupSeconds)
        {
            warmup = TimeSpan.FromSeconds(seconds);
            error = null;
            return true;
        }

        warmup = TimeSpan.Zero;
        error = string.Create(
            CultureInfo.InvariantCulture,
            $"{WarmupFlag} takes seconds from 0 to {MaxWarmupSeconds}."
        );
        return false;
    }

    /// <summary>
    /// Reads the length of the measured window, above 0 seconds up to the longest accepted.
    /// </summary>
    /// <param name="value">The text of the value.</param>
    /// <param name="duration">The length of the measured window, when the value is valid.</param>
    /// <param name="error">The message that names the flag, when the value is not valid; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the value is valid; otherwise, <see langword="false"/>.</returns>
    private static bool TryParseDuration(
        string value,
        out TimeSpan duration,
        [NotNullWhen(false)] out string? error
    )
    {
        if (TryParseSeconds(value, out var seconds) && seconds > 0 && seconds <= MaxDurationSeconds)
        {
            duration = TimeSpan.FromSeconds(seconds);
            error = null;
            return true;
        }

        duration = TimeSpan.Zero;
        error = string.Create(
            CultureInfo.InvariantCulture,
            $"{DurationFlag} takes seconds above 0 up to {MaxDurationSeconds}."
        );
        return false;
    }

    /// <summary>
    /// Reads a number of seconds.
    /// </summary>
    /// <param name="value">The text of the value.</param>
    /// <param name="seconds">The number of seconds, when the value is a number.</param>
    /// <returns><see langword="true"/> when the value is a number; otherwise, <see langword="false"/>.</returns>
    private static bool TryParseSeconds(string value, out double seconds) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds);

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
    /// Gets the names of the servers to run against, or none for all of them.
    /// </summary>
    public ImmutableArray<string> Servers { get; init; } = [];

    /// <summary>
    /// Gets the address of each running server the command line names, by server name.
    /// </summary>
    public FrozenDictionary<string, string> Endpoints { get; init; } =
        FrozenDictionary<string, string>.Empty;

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
