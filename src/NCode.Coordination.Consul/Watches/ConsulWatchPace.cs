// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Watches;

/// <summary>
/// Paces the blocking reads of one watch with a token bucket: a burst of two reads, then one more each quarter of a
/// second, so a watch of values that churn doesn't read in a tight loop.
/// </summary>
/// <param name="time">The clock that the pauses wait on.</param>
/// <exception cref="ArgumentNullException">The clock is null.</exception>
// ADR-1043 rule 2.
internal sealed class ConsulWatchPace(TimeProvider time)
{
    /// <summary>
    /// The most reads that follow one another without a pause.
    /// </summary>
    public const int Burst = 2;

    /// <summary>
    /// Gets the time in which the bucket gains one read.
    /// </summary>
    public static TimeSpan Refill { get; } = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Gets how far ahead of now the bucket may fill again before a read waits: one refill for each read of the burst
    /// after the first.
    /// </summary>
    private static TimeSpan Tolerance { get; } = Refill * (Burst - 1);

    /// <summary>
    /// Gets the clock that the pauses wait on.
    /// </summary>
    private TimeProvider Time { get; } = time ?? throw new ArgumentNullException(nameof(time));

    /// <summary>
    /// Gets or sets the instant at which the bucket is full again, or null before the first read.
    /// </summary>
    private DateTimeOffset? Full { get; set; }

    /// <summary>
    /// Waits until the bucket holds a read, and takes it.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>A task that completes when the read may go out.</returns>
    /// <exception cref="OperationCanceledException">The token is canceled while the read waits.</exception>
    public async ValueTask WaitAsync(CancellationToken cancellationToken)
    {
        var now = Time.GetUtcNow();
        var full = Full ?? now;
        var earliest = full - Tolerance;
        if (now < earliest)
        {
            await Task.Delay(earliest - now, Time, cancellationToken).ConfigureAwait(false);
            now = earliest;
        }

        var start = full > now ? full : now;
        Full = start + Refill;
    }
}
