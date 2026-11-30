// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Globalization;
using Microsoft.Extensions.Hosting;
using NCode.Coordination.Benchmarks.Reporting;

namespace NCode.Coordination.Benchmarks;

/// <summary>
/// The benchmark's command: it reads the options, runs each workload against each server through the coordination
/// composition, and reports the results.
/// </summary>
public static class BenchmarkCommand
{
    /// <summary>
    /// Runs a provider's benchmark as the command line describes it.
    /// </summary>
    /// <param name="provider">The provider's benchmark, which gives the servers and the workloads.</param>
    /// <param name="arguments">The command-line arguments.</param>
    /// <param name="output">The writer that receives the help text, the progress and the report.</param>
    /// <param name="cancellationToken">The token that stops the run.</param>
    /// <returns>0 when the run completes or the help is printed; 2 when an argument is invalid.</returns>
    public static async ValueTask<int> RunAsync(
        BenchmarkProvider provider,
        IReadOnlyList<string> arguments,
        TextWriter output,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);

        var usage = BenchmarkOptions.FormatUsage(provider);
        var serverNames = provider.Servers.Select(definition => definition.Name).ToArray();

        if (!BenchmarkOptions.TryParse(arguments, serverNames, out var options, out var error))
        {
            await output.WriteLineAsync(error);
            await output.WriteAsync(usage);
            return 2;
        }

        if (options.ShowHelp)
        {
            await output.WriteAsync(usage);
            return 0;
        }

        foreach (var name in options.Workloads)
        {
            if (!provider.Workloads.Contains(name))
            {
                await output.WriteLineAsync($"Unknown workload '{name}'.");
                await output.WriteAsync(usage);
                return 2;
            }
        }

        var selected = provider
            .ResolvedWorkloads.Where(workload =>
                options.Workloads.IsEmpty || options.Workloads.Contains(workload.Name)
            )
            .ToImmutableArray();
        var definitions = provider
            .Servers.Where(definition =>
                options.Servers.IsEmpty || options.Servers.Contains(definition.Name)
            )
            .ToImmutableArray();
        var settings = options.ToLoadSettings();
        var rowCapacity = selected.Length * definitions.Length;
        var rows = new List<BenchmarkRow>(rowCapacity);
        var started = new List<(BenchmarkServerDefinition Definition, BenchmarkServer Server)>(
            definitions.Length
        );

        try
        {
            foreach (var definition in definitions)
            {
                var endpoint = options.Endpoints.GetValueOrDefault(definition.Name);
                var server = await definition.StartAsync(endpoint, cancellationToken);
                started.Add((definition, server));
            }

            foreach (var (definition, server) in started)
            {
                var builder = Host.CreateEmptyApplicationBuilder(
                    new HostApplicationBuilderSettings()
                );
                builder.Services.AddCoordination(server.Configure);

                using var host = builder.Build();
                await host.StartAsync(cancellationToken);

                try
                {
                    foreach (var workload in selected)
                    {
                        var result = await workload.RunAsync(
                            host.Services,
                            settings,
                            cancellationToken
                        );
                        rows.Add(new BenchmarkRow(definition.Name, workload.Name, result));

                        var progress = string.Create(
                            CultureInfo.InvariantCulture,
                            $"{definition.Name} {workload.Name}: {result.Load.Throughput:N0} ops/s"
                        );
                        await output.WriteLineAsync(progress);
                    }
                }
                finally
                {
                    await host.StopAsync(cancellationToken);
                }
            }
        }
        catch (Exception exception)
        {
            var disposalFailures = await DisposeResourcesAsync(started);
            if (disposalFailures.Count == 0)
            {
                throw;
            }

            throw new AggregateException(
                "The run failed, and not every server's resource was disposed.",
                [exception, .. disposalFailures]
            );
        }

        var failures = await DisposeResourcesAsync(started);
        if (failures.Count != 0)
        {
            throw new AggregateException("Not every server's resource was disposed.", failures);
        }

        var report = MarkdownReport.Format(rows, settings);
        await output.WriteAsync(report);

        if (options.Output is { } path)
        {
            var fullPath = Path.GetFullPath(path);
            var folder = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            await File.WriteAllTextAsync(fullPath, report, cancellationToken);
        }

        return 0;
    }

    /// <summary>
    /// Disposes the resource of each server that started, each inside its own <c>try</c> so that one failing disposal
    /// never skips the rest.
    /// </summary>
    /// <param name="started">The servers that started, with the definitions that started them.</param>
    /// <returns>The exceptions the disposals threw, which is empty when every disposal succeeded.</returns>
    private static async ValueTask<IReadOnlyList<Exception>> DisposeResourcesAsync(
        IReadOnlyList<(BenchmarkServerDefinition Definition, BenchmarkServer Server)> started
    )
    {
        var failures = new List<Exception>();

        foreach (var (_, server) in started)
        {
            if (server.Resource is not { } resource)
            {
                continue;
            }

            try
            {
                await resource.DisposeAsync();
            }
            catch (Exception exception)
            {
                failures.Add(exception);
            }
        }

        return failures;
    }
}
