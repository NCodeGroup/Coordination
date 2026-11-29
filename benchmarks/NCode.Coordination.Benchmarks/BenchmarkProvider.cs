// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Text.RegularExpressions;
using NCode.Coordination.Benchmarks.Workloads;

namespace NCode.Coordination.Benchmarks;

/// <summary>
/// A provider's benchmark: the project that runs it, the servers it runs against and the workloads it drives.
/// </summary>
public sealed partial class BenchmarkProvider
{
    /// <summary>
    /// The text every flag starts with.
    /// </summary>
    private const string FlagPrefix = "--";

    /// <summary>
    /// Initializes a new instance of the <see cref="BenchmarkProvider"/> class.
    /// </summary>
    /// <param name="project">The path of the benchmark's project, for the help text.</param>
    /// <param name="description">The one-line description of the benchmark, for the help text.</param>
    /// <param name="servers">The servers the benchmark runs against, in order.</param>
    /// <param name="workloads">The names of the workloads the benchmark runs, in order.</param>
    /// <exception cref="ArgumentException">
    /// The project or description is empty, a sequence is empty, a server name is malformed, is a flag the benchmark
    /// reads itself or is used twice, or a workload name is repeated or unknown.
    /// </exception>
    public BenchmarkProvider(
        string project,
        string description,
        IEnumerable<BenchmarkServerDefinition> servers,
        IEnumerable<string> workloads
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        ArgumentNullException.ThrowIfNull(servers);
        ArgumentNullException.ThrowIfNull(workloads);

        Project = project;
        Description = description;
        Servers = ValidateServers(servers);
        Workloads = ValidateWorkloads(workloads, out var resolved);
        ResolvedWorkloads = resolved;
    }

    /// <summary>
    /// Gets the path of the benchmark's project, for the help text.
    /// </summary>
    public string Project { get; }

    /// <summary>
    /// Gets the one-line description of the benchmark, for the help text.
    /// </summary>
    public string Description { get; }

    /// <summary>
    /// Gets the servers the benchmark runs against, in order.
    /// </summary>
    public ImmutableArray<BenchmarkServerDefinition> Servers { get; }

    /// <summary>
    /// Gets the names of the workloads the benchmark runs, in order.
    /// </summary>
    public ImmutableArray<string> Workloads { get; }

    /// <summary>
    /// Gets the workloads the benchmark runs, in order.
    /// </summary>
    internal ImmutableArray<IWorkload> ResolvedWorkloads { get; }

    /// <summary>
    /// Gets the pattern a server name must match: lowercase letters and digits, in words joined by single hyphens.
    /// </summary>
    /// <returns>The regular expression.</returns>
    [GeneratedRegex(@"^[a-z0-9]+(?:-[a-z0-9]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex ServerNamePattern();

    /// <summary>
    /// Copies the servers and checks their names.
    /// </summary>
    /// <param name="servers">The servers to check.</param>
    /// <returns>The servers, in order.</returns>
    private static ImmutableArray<BenchmarkServerDefinition> ValidateServers(
        IEnumerable<BenchmarkServerDefinition> servers
    )
    {
        ImmutableArray<BenchmarkServerDefinition> copy = [.. servers];
        if (copy.IsEmpty)
        {
            throw new ArgumentException(
                "A benchmark runs against at least one server.",
                nameof(servers)
            );
        }

        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (var server in copy)
        {
            var name = server.Name;
            if (!ServerNamePattern().IsMatch(name))
            {
                throw new ArgumentException(
                    $"The server name '{name}' must be lowercase letters and digits, in words joined by single hyphens.",
                    nameof(servers)
                );
            }

            if (BenchmarkOptions.IsOwnFlag(FlagPrefix + name))
            {
                throw new ArgumentException(
                    $"The server name '{name}' is a flag the benchmark reads itself.",
                    nameof(servers)
                );
            }

            if (!seen.Add(name))
            {
                throw new ArgumentException(
                    $"The server name '{name}' is used twice.",
                    nameof(servers)
                );
            }
        }

        return copy;
    }

    /// <summary>
    /// Copies the workload names and resolves each to a workload.
    /// </summary>
    /// <param name="workloads">The names of the workloads to check.</param>
    /// <param name="resolved">The workloads, in order.</param>
    /// <returns>The names, in order.</returns>
    private static ImmutableArray<string> ValidateWorkloads(
        IEnumerable<string> workloads,
        out ImmutableArray<IWorkload> resolved
    )
    {
        ImmutableArray<string> copy = [.. workloads];
        if (copy.IsEmpty)
        {
            throw new ArgumentException(
                "A benchmark runs at least one workload.",
                nameof(workloads)
            );
        }

        HashSet<string> seen = new(StringComparer.Ordinal);
        var builder = ImmutableArray.CreateBuilder<IWorkload>(copy.Length);
        foreach (var name in copy)
        {
            if (!seen.Add(name))
            {
                throw new ArgumentException(
                    $"The workload '{name}' is named twice.",
                    nameof(workloads)
                );
            }

            builder.Add(
                BenchmarkWorkloads.Find(name)
                    ?? throw new ArgumentException(
                        $"The workload '{name}' is not one the harness has.",
                        nameof(workloads)
                    )
            );
        }

        resolved = builder.MoveToImmutable();
        return copy;
    }
}
