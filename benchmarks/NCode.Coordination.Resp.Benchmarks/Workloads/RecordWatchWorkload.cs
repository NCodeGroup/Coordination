// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;
using NCode.Coordination.Resp.Benchmarks.Measurement;

namespace NCode.Coordination.Resp.Benchmarks.Workloads;

/// <summary>
/// Swaps records under one prefix that a single watcher reads, as a settings store does for each change.
/// </summary>
internal sealed class RecordWatchWorkload : IWorkload
{
    /// <summary>
    /// Gets how long the watcher may go without a delivery before the workload stops waiting for the rest.
    /// </summary>
    private static TimeSpan Quiet { get; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Gets the longest the workload waits for deliveries after the load ends.
    /// </summary>
    private static TimeSpan Limit { get; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets the value that every record carries.
    /// </summary>
    private static ReadOnlyMemory<byte> Value { get; } = new byte[64];

    /// <inheritdoc />
    public string Name => "record-watch";

    /// <inheritdoc />
    public async ValueTask<WorkloadResult> RunAsync(
        IServiceProvider services,
        LoadSettings settings,
        CancellationToken cancellationToken
    )
    {
        var records = services.GetRequiredService<IRecordService>();
        var watches = services.GetRequiredService<IRecordWatchService>();
        var keyspace = WorkloadState.CreateKeyspace();
        var timeToLive = WorkloadState.CreateTimeToLive(settings);
        var lifetime = RecordLifetime.ForTimeToLive(timeToLive);
        var tally = new SubscriberTally();

        using var subscription = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        var prefix = keyspace.CreateKey("watched");
        await using var enumerator = watches
            .WatchPrefixAsync(prefix, null, null, subscription.Token)
            .GetAsyncEnumerator(subscription.Token);

        if (!await enumerator.MoveNextAsync())
        {
            throw new InvalidOperationException("The subscription ended before it started.");
        }

        var reader = ReadAsync(enumerator, tally, subscription.Token);
        try
        {
            var revisions = new Revision[settings.Concurrency];
            for (var worker = 0; worker < revisions.Length; worker++)
            {
                var key = keyspace.CreateKey("watched", (long)worker);
                var created = await records.CreateAsync(
                    key,
                    Value,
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
                    var key = keyspace.CreateKey("watched", (long)worker);
                    var result = await records.CompareAndSwapAsync(
                        key,
                        revisions[worker],
                        Value,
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

            await tally.WaitForDeliveriesAsync(Quiet, Limit, cancellationToken);

            return new WorkloadResult(load, tally.ToCounts());
        }
        finally
        {
            await subscription.CancelAsync();
            await reader;
        }
    }

    /// <summary>
    /// Reads the watch until it ends or is stopped, counting each written record and each resync in the tally.
    /// </summary>
    /// <param name="enumerator">The watch's enumerator, whose initial resync was already read.</param>
    /// <param name="tally">The tally that counts what the watcher receives.</param>
    /// <param name="stop">The token whose cancellation ends the read without an error.</param>
    /// <returns>The task that completes when the read ends.</returns>
    private static async Task ReadAsync(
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
