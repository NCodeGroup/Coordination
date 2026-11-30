// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;
using NCode.Coordination.Benchmarks.Measurement;

namespace NCode.Coordination.Benchmarks.Workloads;

/// <summary>
/// Increments one shared counter from every worker, as a rate limit does for each request it counts.
/// </summary>
internal sealed class CounterWorkload : IWorkload
{
    /// <inheritdoc />
    public string Name => BenchmarkWorkloadNames.Counter;

    /// <inheritdoc />
    public async ValueTask<WorkloadResult> RunAsync(
        IServiceProvider services,
        LoadSettings settings,
        CancellationToken cancellationToken
    )
    {
        var counters = services.GetRequiredService<ICounterService>();
        var keyspace = WorkloadState.CreateKeyspace();
        var key = keyspace.CreateKey("counter");
        var timeToLive = WorkloadState.CreateTimeToLive(settings);

        var load = await LoadRunner.RunAsync(
            settings,
            async (_, _, ct) => await counters.IncrementAsync(key, 1, timeToLive, null, ct),
            cancellationToken
        );

        return new WorkloadResult(load, null);
    }
}
