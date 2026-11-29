// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;
using NCode.Coordination.Resp.Benchmarks.Measurement;

namespace NCode.Coordination.Resp.Benchmarks.Workloads;

/// <summary>
/// Publishes to one topic that a single subscriber reads, as a settings change reaches its watchers.
/// </summary>
internal sealed class NotificationWorkload : IWorkload
{
    /// <summary>
    /// Gets how long the subscriber may go without a delivery before the workload stops waiting for the rest.
    /// </summary>
    private static TimeSpan Quiet { get; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Gets the longest the workload waits for deliveries after the load ends.
    /// </summary>
    private static TimeSpan Limit { get; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets the payload that every notification carries.
    /// </summary>
    private static ReadOnlyMemory<byte> Payload { get; } = new byte[64];

    /// <inheritdoc />
    public string Name => "notification";

    /// <inheritdoc />
    public async ValueTask<WorkloadResult> RunAsync(
        IServiceProvider services,
        LoadSettings settings,
        CancellationToken cancellationToken
    )
    {
        var notifications = services.GetRequiredService<INotificationService>();
        var topic = WorkloadState.CreateKeyspace().CreateKey("topic");
        var tally = new SubscriberTally();

        using var subscription = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        await using var enumerator = notifications
            .SubscribeAsync(topic, null, subscription.Token)
            .GetAsyncEnumerator(subscription.Token);

        if (!await enumerator.MoveNextAsync())
        {
            throw new InvalidOperationException("The subscription ended before it started.");
        }

        var reader = ReadAsync(enumerator, tally, subscription.Token);
        try
        {
            var load = await LoadRunner.RunAsync(
                settings,
                async (_, _, ct) =>
                {
                    await notifications.PublishAsync(topic, Payload, null, ct);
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
    /// Reads the subscription until it ends or is stopped, counting each delivery and each resync in the tally.
    /// </summary>
    /// <param name="enumerator">The subscription's enumerator, whose initial resync was already read.</param>
    /// <param name="tally">The tally that counts what the subscriber receives.</param>
    /// <param name="stop">The token whose cancellation ends the read without an error.</param>
    /// <returns>The task that completes when the read ends.</returns>
    private static async Task ReadAsync(
        IAsyncEnumerator<Notification> enumerator,
        SubscriberTally tally,
        CancellationToken stop
    )
    {
        try
        {
            while (await enumerator.MoveNextAsync())
            {
                if (enumerator.Current.IsResync)
                {
                    tally.CountResync();
                }
                else
                {
                    tally.CountDelivery();
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The workload stopped the subscription.
        }
    }
}
