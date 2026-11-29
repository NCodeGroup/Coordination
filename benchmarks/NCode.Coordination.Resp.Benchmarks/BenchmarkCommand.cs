// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Globalization;
using Microsoft.Extensions.Hosting;
using NCode.Coordination.Resp.Benchmarks.Reporting;
using NCode.Coordination.Resp.Benchmarks.Servers;
using NCode.Coordination.Resp.Benchmarks.Workloads;

namespace NCode.Coordination.Resp.Benchmarks;

/// <summary>
/// The benchmark's command: it reads the options, runs each workload against each server through the coordination
/// composition, and reports the results.
/// </summary>
internal static class BenchmarkCommand
{
    /// <summary>
    /// Gets the workloads the benchmark can run, each of which a <c>--workload</c> argument selects by name.
    /// </summary>
    private static ImmutableArray<IWorkload> Workloads { get; } =
    [
        new OccurrenceWorkload(),
        new RecordSwapWorkload(false),
        new RecordSwapWorkload(true),
        new CounterWorkload(),
        new LeaseWorkload(),
        new NotificationWorkload(),
        new RecordWatchWorkload(),
    ];

    /// <summary>
    /// Runs the benchmark as the command line describes it.
    /// </summary>
    /// <param name="arguments">The command-line arguments.</param>
    /// <param name="output">The writer that receives the help text, the progress and the report.</param>
    /// <param name="cancellationToken">The token that stops the run.</param>
    /// <returns>0 when the run completes or the help is printed; 2 when an argument is invalid.</returns>
    public static async ValueTask<int> RunAsync(
        IReadOnlyList<string> arguments,
        TextWriter output,
        CancellationToken cancellationToken
    )
    {
        if (!BenchmarkOptions.TryParse(arguments, out var options, out var error))
        {
            await output.WriteLineAsync(error);
            await output.WriteAsync(BenchmarkOptions.Usage);
            return 2;
        }

        if (options.ShowHelp)
        {
            await output.WriteAsync(BenchmarkOptions.Usage);
            return 0;
        }

        foreach (var name in options.Workloads)
        {
            if (!Workloads.Any(workload => workload.Name == name))
            {
                await output.WriteLineAsync($"Unknown workload '{name}'.");
                await output.WriteAsync(BenchmarkOptions.Usage);
                return 2;
            }
        }

        var selected = Workloads
            .Where(workload =>
                options.Workloads.IsEmpty || options.Workloads.Contains(workload.Name)
            )
            .ToImmutableArray();
        var settings = options.ToLoadSettings();
        var rows = new List<BenchmarkRow>();

        await using var servers = await BenchmarkServers.StartAsync(options, cancellationToken);
        foreach (var server in servers.Servers)
        {
            var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
            builder.Services.AddCoordination(coordination =>
                coordination
                    .AddRespProvider(resp =>
                    {
                        resp.Configuration = server.Endpoint;
                        resp.Profile = server.Profile;
                    })
                    .Bind(new ProviderBinding(RespCoordinationBuilderExtensions.ProviderName))
            );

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
                    rows.Add(new BenchmarkRow(server.Name, workload.Name, result));

                    var progress = string.Create(
                        CultureInfo.InvariantCulture,
                        $"{server.Name} {workload.Name}: {result.Load.Throughput:N0} ops/s"
                    );
                    await output.WriteLineAsync(progress);
                }
            }
            finally
            {
                await host.StopAsync(cancellationToken);
            }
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
}
