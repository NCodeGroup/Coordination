// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;
using NCode.Coordination.Benchmarks.Measurement;

namespace NCode.Coordination.Benchmarks.Workloads;

/// <summary>
/// Swaps a record of each worker's own against its last revision, as a session store does for each refresh.
/// </summary>
/// <param name="keyspacePerWorker">Whether each worker writes in a keyspace of its own, rather than one shared keyspace.</param>
internal sealed class RecordSwapWorkload(bool keyspacePerWorker) : IWorkload
{
    /// <inheritdoc />
    public string Name =>
        keyspacePerWorker
            ? BenchmarkWorkloadNames.RecordSwapSpread
            : BenchmarkWorkloadNames.RecordSwap;

    /// <inheritdoc />
    public async ValueTask<WorkloadResult> RunAsync(
        IServiceProvider services,
        LoadSettings settings,
        CancellationToken cancellationToken
    )
    {
        var records = services.GetRequiredService<IRecordService>();
        var timeToLive = WorkloadState.CreateTimeToLive(settings);
        var lifetime = RecordLifetime.ForTimeToLive(timeToLive);

        var keyspaces = new Keyspace[settings.Concurrency];
        var shared = keyspacePerWorker ? null : WorkloadState.CreateKeyspace();
        for (var worker = 0; worker < keyspaces.Length; worker++)
        {
            keyspaces[worker] = shared ?? WorkloadState.CreateKeyspace();
        }

        var revisions = new Revision[keyspaces.Length];
        for (var worker = 0; worker < revisions.Length; worker++)
        {
            var key = keyspaces[worker].CreateKey("record", (long)worker);
            var created = await records.CreateAsync(
                key,
                WorkloadState.Payload,
                lifetime,
                null,
                cancellationToken
            );

            revisions[worker] = created.Revision
                ?? throw new InvalidOperationException(
                    $"The record creation was {created.Status}."
                );
        }

        var load = await LoadRunner.RunAsync(
            settings,
            async (worker, _, ct) =>
            {
                var key = keyspaces[worker].CreateKey("record", (long)worker);
                var result = await records.CompareAndSwapAsync(
                    key,
                    revisions[worker],
                    WorkloadState.Payload,
                    lifetime,
                    null,
                    ct
                );

                revisions[worker] = result.Revision
                    ?? throw new InvalidOperationException(
                        $"The compare-and-swap was {result.Status}."
                    );
            },
            cancellationToken
        );

        return new WorkloadResult(load, null);
    }
}
