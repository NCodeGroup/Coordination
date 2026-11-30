// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;
using NCode.Coordination.Benchmarks.Measurement;

namespace NCode.Coordination.Benchmarks.Workloads;

/// <summary>
/// Records a new occurrence on every call, as a replay guard does for each proof it sees.
/// </summary>
internal sealed class OccurrenceWorkload : IWorkload
{
    /// <inheritdoc />
    public string Name => BenchmarkWorkloadNames.Occurrence;

    /// <inheritdoc />
    public async ValueTask<WorkloadResult> RunAsync(
        IServiceProvider services,
        LoadSettings settings,
        CancellationToken cancellationToken
    )
    {
        var occurrences = services.GetRequiredService<IOccurrenceService>();
        var keyspace = WorkloadState.CreateKeyspace();
        var timeToLive = WorkloadState.CreateTimeToLive(settings);

        var load = await LoadRunner.RunAsync(
            settings,
            async (worker, iteration, ct) =>
            {
                var key = keyspace.CreateKey("occurrence", (long)worker, iteration);
                var status = await occurrences.TryRecordAsync(key, timeToLive, null, ct);

                if (status == OccurrenceStatus.Duplicate)
                {
                    throw new InvalidOperationException(
                        "A new occurrence was reported as a duplicate."
                    );
                }
            },
            cancellationToken
        );

        return new WorkloadResult(load, null);
    }
}
