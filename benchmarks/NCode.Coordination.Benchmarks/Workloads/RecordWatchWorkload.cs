// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;
using NCode.Coordination.Benchmarks.Measurement;

namespace NCode.Coordination.Benchmarks.Workloads;

/// <summary>
/// Swaps records that watchers read, as a settings store does for each change: all callers in one keyspace that one
/// watcher reads, or, when each caller has a keyspace of its own, a watcher for each keyspace.
/// </summary>
/// <param name="keyspacePerWorker">Whether each worker writes in a keyspace of its own, each with one watcher, rather than one shared keyspace.</param>
internal sealed class RecordWatchWorkload(bool keyspacePerWorker) : IWorkload
{
    /// <inheritdoc />
    public string Name =>
        keyspacePerWorker
            ? BenchmarkWorkloadNames.RecordWatchSpread
            : BenchmarkWorkloadNames.RecordWatch;

    /// <inheritdoc />
    public async ValueTask<WorkloadResult> RunAsync(
        IServiceProvider services,
        LoadSettings settings,
        CancellationToken cancellationToken
    )
    {
        var records = services.GetRequiredService<IRecordService>();
        var watches = services.GetRequiredService<IRecordWatchService>();
        var timeToLive = WorkloadState.CreateTimeToLive(settings);
        var lifetime = RecordLifetime.ForTimeToLive(timeToLive);
        var tally = new SubscriberTally();

        var keyspaces = new Keyspace[settings.Concurrency];
        var shared = keyspacePerWorker ? null : WorkloadState.CreateKeyspace();
        for (var worker = 0; worker < keyspaces.Length; worker++)
        {
            keyspaces[worker] = shared ?? WorkloadState.CreateKeyspace();
        }

        Keyspace[] watched = shared is null ? keyspaces : [shared];

        using var subscription = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        var enumerators = new List<IAsyncEnumerator<RecordChange>>(watched.Length);
        var readers = new List<Task>(watched.Length);
        try
        {
            foreach (var keyspace in watched)
            {
                var prefix = keyspace.CreateKey("watched");
                var enumerator = watches
                    .WatchPrefixAsync(prefix, null, null, subscription.Token)
                    .GetAsyncEnumerator(subscription.Token);
                enumerators.Add(enumerator);

                if (!await enumerator.MoveNextAsync())
                {
                    throw new InvalidOperationException(
                        "The subscription ended before it started."
                    );
                }

                var reader = ReadAsync(enumerator, tally, subscription.Token).AsTask();
                readers.Add(reader);
            }

            var revisions = new Revision[settings.Concurrency];
            for (var worker = 0; worker < revisions.Length; worker++)
            {
                var key = keyspaces[worker].CreateKey("watched", (long)worker);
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
                tally.CountSent();
            }

            var load = await LoadRunner.RunAsync(
                settings,
                async (worker, _, ct) =>
                {
                    var key = keyspaces[worker].CreateKey("watched", (long)worker);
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
                    tally.CountSent();
                },
                cancellationToken
            );

            await tally.WaitForDeliveriesAsync(
                WorkloadState.DeliveryQuiet,
                WorkloadState.DeliveryLimit,
                cancellationToken
            );

            return new WorkloadResult(load, tally.ToCounts());
        }
        finally
        {
            await subscription.CancelAsync();
            try
            {
                await Task.WhenAll(readers);
            }
            finally
            {
                foreach (var enumerator in enumerators)
                {
                    await enumerator.DisposeAsync();
                }
            }
        }
    }

    /// <summary>
    /// Reads the watch until it ends or is stopped, counting each written record and each resync in the tally.
    /// </summary>
    /// <param name="enumerator">The watch's enumerator, whose initial resync was already read.</param>
    /// <param name="tally">The tally that counts what the watcher receives.</param>
    /// <param name="stop">The token whose cancellation ends the read without an error.</param>
    /// <returns>The task that completes when the read ends.</returns>
    private static async ValueTask ReadAsync(
        IAsyncEnumerator<RecordChange> enumerator,
        SubscriberTally tally,
        CancellationToken stop
    )
    {
        try
        {
            while (await enumerator.MoveNextAsync())
            {
                var change = enumerator.Current;
                if (change.IsResync)
                {
                    tally.CountResync();
                }
                else if (change.Kind == RecordChangeKind.Written)
                {
                    tally.CountDelivery();
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The workload stopped the watch.
        }
    }
}
