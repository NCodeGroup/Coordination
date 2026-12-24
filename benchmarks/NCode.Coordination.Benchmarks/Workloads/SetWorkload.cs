// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NCode.Coordination.Benchmarks.Measurement;

namespace NCode.Coordination.Benchmarks.Workloads;

/// <summary>
/// Adds a member of each worker's own to one shared set from every worker, as a node that announces itself in a set of
/// live nodes does at each heartbeat.
/// </summary>
/// <param name="isSpread">
/// True to spread the workers over <see cref="SpreadHosts"/> hosts, each with a provider of its own as each node of a
/// cluster has; false to run every worker on the run's own host.
/// </param>
internal sealed class SetWorkload(bool isSpread) : IWorkload
{
    /// <summary>
    /// The number of hosts that the workers are spread over.
    /// </summary>
    public const int SpreadHosts = 4;

    /// <inheritdoc />
    public string Name =>
        isSpread ? BenchmarkWorkloadNames.SetAddHosts : BenchmarkWorkloadNames.SetAdd;

    /// <inheritdoc />
    public async ValueTask<WorkloadResult> RunAsync(
        IServiceProvider services,
        LoadSettings settings,
        CancellationToken cancellationToken
    )
    {
        if (!isSpread)
        {
            var sets = services.GetRequiredService<ISetService>();
            return await RunAsync([sets], settings, cancellationToken);
        }

        var server = services.GetRequiredService<BenchmarkServer>();
        List<IHost> hosts = [];
        try
        {
            List<ISetService> spread = [];
            for (var number = 0; number < SpreadHosts; number++)
            {
                var host = BenchmarkHost.Create(server);
                hosts.Add(host);
                await host.StartAsync(cancellationToken);
                var sets = host.Services.GetRequiredService<ISetService>();
                spread.Add(sets);
            }

            return await RunAsync(spread, settings, cancellationToken);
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
    /// Adds each worker's own member to one set from every worker, each through the service of its host.
    /// </summary>
    /// <param name="sets">The set service of each host.</param>
    /// <param name="settings">The callers, warm-up and measured window.</param>
    /// <param name="cancellationToken">The token that ends the run early.</param>
    /// <returns>What the run produced.</returns>
    private static async ValueTask<WorkloadResult> RunAsync(
        List<ISetService> sets,
        LoadSettings settings,
        CancellationToken cancellationToken
    )
    {
        var keyspace = WorkloadState.CreateKeyspace();
        var key = keyspace.CreateKey("set");
        var timeToLive = WorkloadState.CreateTimeToLive(settings);
        var members = new KeySegment[settings.Concurrency];
        for (var worker = 0; worker < members.Length; worker++)
        {
            members[worker] = KeySegment.FromInt64(worker);
        }

        var load = await LoadRunner.RunAsync(
            settings,
            async (worker, _, ct) =>
            {
                var set = sets[worker % sets.Count];
                await set.AddAsync(key, members[worker], timeToLive, null, ct);
            },
            cancellationToken
        );

        return new WorkloadResult(load, null);
    }
}
