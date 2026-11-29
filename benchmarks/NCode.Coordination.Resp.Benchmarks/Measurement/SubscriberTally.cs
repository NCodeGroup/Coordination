// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;

namespace NCode.Coordination.Resp.Benchmarks.Measurement;

/// <summary>
/// Counts what a workload sent and what its subscriber delivered, safely across the threads that do each.
/// </summary>
internal sealed class SubscriberTally
{
    /// <summary>
    /// Gets how long the wait sleeps between looks at the counts.
    /// </summary>
    private static TimeSpan PollInterval { get; } = TimeSpan.FromMilliseconds(10);

    /// <summary>
    /// The number of messages or writes the run has sent; only <see cref="Interlocked"/> reads and writes it.
    /// </summary>
    private long _sent;

    /// <summary>
    /// The number of messages or changes the subscriber has delivered; only <see cref="Interlocked"/> reads and
    /// writes it.
    /// </summary>
    private long _delivered;

    /// <summary>
    /// The number of resyncs the subscriber has received after its first item; only <see cref="Interlocked"/> reads
    /// and writes it.
    /// </summary>
    private long _resyncs;

    /// <summary>
    /// Gets the number of messages or writes the run has sent.
    /// </summary>
    public long Sent => Interlocked.Read(ref _sent);

    /// <summary>
    /// Gets the number of messages or changes the subscriber has delivered.
    /// </summary>
    public long Delivered => Interlocked.Read(ref _delivered);

    /// <summary>
    /// Gets the number of resyncs the subscriber has received after its first item.
    /// </summary>
    public long Resyncs => Interlocked.Read(ref _resyncs);

    /// <summary>
    /// Counts one message or write the run sent.
    /// </summary>
    public void CountSent() => Interlocked.Increment(ref _sent);

    /// <summary>
    /// Counts one message or change the subscriber delivered.
    /// </summary>
    public void CountDelivery() => Interlocked.Increment(ref _delivered);

    /// <summary>
    /// Counts one resync the subscriber received.
    /// </summary>
    public void CountResync() => Interlocked.Increment(ref _resyncs);

    /// <summary>
    /// Takes the counts as they stand.
    /// </summary>
    /// <returns>The messages sent, those delivered and the resyncs.</returns>
    public SubscriberCounts ToCounts() => new(Sent, Delivered, Resyncs);

    /// <summary>
    /// Waits until the subscriber has delivered everything sent, deliveries stop for a quiet period, or the limit
    /// passes.
    /// </summary>
    /// <param name="quiet">How long deliveries may stay unchanged before the wait ends.</param>
    /// <param name="limit">The longest the wait may last.</param>
    /// <param name="cancellationToken">The token that stops the wait.</param>
    /// <returns>A task that completes when the wait ends.</returns>
    /// <exception cref="OperationCanceledException">The token was canceled.</exception>
    public async ValueTask WaitForDeliveriesAsync(
        TimeSpan quiet,
        TimeSpan limit,
        CancellationToken cancellationToken
    )
    {
        var started = Stopwatch.GetTimestamp();
        var lastChange = started;
        var lastDelivered = Delivered;

        while (Delivered < Sent)
        {
            var now = Stopwatch.GetTimestamp();

            var delivered = Delivered;
            if (delivered != lastDelivered)
            {
                lastDelivered = delivered;
                lastChange = now;
            }
            else if (Stopwatch.GetElapsedTime(lastChange, now) >= quiet)
            {
                return;
            }

            if (Stopwatch.GetElapsedTime(started, now) >= limit)
            {
                return;
            }

            await Task.Delay(PollInterval, cancellationToken);
        }
    }
}
