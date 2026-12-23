// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Server;

namespace NCode.Coordination.Consul.Watches;

/// <summary>
/// Reads in a blocking read that a deadline on the caller's clock cuts short: no write marks the passing of a deadline,
/// so a reader that waits for one gives the blocking read up once the deadline passes and reads again.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <exception cref="ArgumentNullException">The store is null.</exception>
// ADR-1042 rules 5 and 6, and ADR-1043 rules 4 and 6.
internal sealed class ConsulTimedRead(ConsulStore store)
{
    /// <summary>
    /// The longest that one timer of a read runs, 24 days, well within the longest delay that a timer takes,
    /// 4,294,967,294 milliseconds or about 49.7 days. A deadline further away ends the read when its timer ends, as if
    /// the deadline had passed.
    /// </summary>
    public const long LongestTimerMilliseconds = 2_073_600_000;

    /// <summary>
    /// Gets what the services of the primitives share.
    /// </summary>
    private ConsulStore Store { get; } = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>
    /// Gets the seam that sends the requests to Consul.
    /// </summary>
    private ConsulServer Server => Store.Server;

    /// <summary>
    /// Gets the clock that the deadlines are measured on.
    /// </summary>
    private TimeProvider Time => Store.Time;

    /// <summary>
    /// Reads a path in a blocking read, and gives the read up when a deadline passes first on the caller's clock, or
    /// the longest timer of a read ends first.
    /// </summary>
    /// <param name="path">The path that the read reads.</param>
    /// <param name="blocking">The blocking read of the path.</param>
    /// <param name="deadline">The deadline, as Unix milliseconds.</param>
    /// <param name="cancellationToken">The token that cancels the read.</param>
    /// <returns>What the blocking read found, or null when the deadline passed, or the timer ended, first.</returns>
    /// <exception cref="ArgumentNullException">The path is null.</exception>
    /// <exception cref="OperationCanceledException">The token is canceled.</exception>
    /// <exception cref="CoordinationException">The read failed.</exception>
    public async ValueTask<ConsulKvRead?> ReadBeforeAsync(
        string path,
        ConsulRead blocking,
        ulong deadline,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(path);

        // The timer starts before the read, so a clock that moves while the read waits always ends it. For a deadline
        // too far away for one timer, it ends sooner, and the reader reads again as if the deadline had passed.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var now = ConsulDeadline.Now(Time);
        var left = Math.Clamp((long)deadline - now, 0L, LongestTimerMilliseconds);
        var remaining = TimeSpan.FromMilliseconds(left);
        var timer = Task.Delay(remaining, Time, stop.Token);

        // A clock that moved past the deadline as the timer started leaves the timer behind it, so it never ends.
        var started = ConsulDeadline.Now(Time);
        if (ConsulDeadline.IsPast(deadline, started))
        {
            await stop.CancelAsync().ConfigureAwait(false);

            return null;
        }

        var change = Server.ReadAsync(path, blocking, stop.Token).AsTask();
        var first = await Task.WhenAny(timer, change).ConfigureAwait(false);
        await stop.CancelAsync().ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        if (first == change)
        {
            return await change.ConfigureAwait(false);
        }

        try
        {
            await change.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The read was given up for the deadline, which is how it was meant to end.
        }

        return null;
    }
}
