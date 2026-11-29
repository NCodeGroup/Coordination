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
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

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
        var lifetime = RecordLifetime.ForTimeToLive(WorkloadState.CreateTimeToLive(settings));
        var tally = new SubscriberTally();

        using var subscription = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        await using var enumerator = watches
            .WatchPrefixAsync(keyspace.CreateKey("watched"), null, null, subscription.Token)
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
                var created = await records.CreateAsync(
                    keyspace.CreateKey("watched", (long)worker),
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
                    var result = await records.CompareAndSwapAsync(
                        keyspace.CreateKey("watched", (long)worker),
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
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }
}
