// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NCode.Coordination.Benchmarks.Measurement;

namespace NCode.Coordination.Benchmarks.Workloads;

/// <summary>
/// Increments one shared counter from every worker, as a rate limit does for each request it counts.
/// </summary>
/// <param name="isSpread">
/// True to spread the workers over <see cref="SpreadHosts"/> hosts, each with a provider of its own as each node of a
/// cluster has; false to run every worker on the run's own host.
/// </param>
internal sealed class CounterWorkload(bool isSpread) : IWorkload
{
    /// <summary>
    /// The number of hosts that the workers are spread over.
    /// </summary>
    public const int SpreadHosts = 4;

    /// <inheritdoc />
    public string Name =>
        isSpread ? BenchmarkWorkloadNames.CounterHosts : BenchmarkWorkloadNames.Counter;

    /// <inheritdoc />
    public async ValueTask<WorkloadResult> RunAsync(
        IServiceProvider services,
        LoadSettings settings,
        CancellationToken cancellationToken
    )
    {
        if (!isSpread)
        {
            var counter = services.GetRequiredService<ICounterService>();
            return await RunAsync([counter], settings, cancellationToken);
        }

        var server = services.GetRequiredService<BenchmarkServer>();
        List<IHost> hosts = [];
        try
        {
            List<ICounterService> counters = [];
            for (var number = 0; number < SpreadHosts; number++)
            {
                var host = BenchmarkHost.Create(server);
                hosts.Add(host);
                await host.StartAsync(cancellationToken);
                var counter = host.Services.GetRequiredService<ICounterService>();
                counters.Add(counter);
            }

            return await RunAsync(counters, settings, cancellationToken);
        }
        finally
        {
            foreach (var host in hosts)
            {
                await host.StopAsync(CancellationToken.None);
                host.Dispose();
            }
        }
    }

    /// <summary>
    /// Increments one counter from every worker, each through the service of its host.
    /// </summary>
    /// <param name="counters">The counter service of each host.</param>
    /// <param name="settings">The callers, warm-up and measured window.</param>
    /// <param name="cancellationToken">The token that ends the run early.</param>
    /// <returns>What the run produced.</returns>
    private static async ValueTask<WorkloadResult> RunAsync(
        List<ICounterService> counters,
        LoadSettings settings,
        CancellationToken cancellationToken
    )
    {
        var keyspace = WorkloadState.CreateKeyspace();
        var key = keyspace.CreateKey("counter");
        var timeToLive = WorkloadState.CreateTimeToLive(settings);

        var load = await LoadRunner.RunAsync(
            settings,
            async (worker, _, ct) =>
            {
                var counter = counters[worker % counters.Count];
                await counter.IncrementAsync(key, 1, timeToLive, null, ct);
            },
            cancellationToken
        );

        return new WorkloadResult(load, null);
    }
}
