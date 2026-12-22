// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Server;

namespace NCode.Coordination.Consul.Ownership;

/// <summary>
/// Waits until a read of a resource's keys finds the resource released: it reads the keys again in blocking reads, and,
/// since no write marks the passing of a deadline, reads them again once the earliest deadline that a read found has
/// passed on the caller's clock.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <exception cref="ArgumentNullException">The store is null.</exception>
// ADR-1042 rules 5 and 6.
internal sealed class ConsulReleaseWait(ConsulStore store)
{
    /// <summary>
    /// The longest that one timer of a wait runs, 24 days, well within the longest delay that a timer takes,
    /// 4,294,967,294 milliseconds or about 49.7 days. A wait for a deadline further away reads the keys again each time
    /// its timer ends.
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
    /// Waits until a read of one key finds a resource released.
    /// </summary>
    /// <param name="path">The key's path.</param>
    /// <param name="held">
    /// Reads what a read found, at an instant on the caller's clock as Unix milliseconds: null when the resource is
    /// released, 0 when a grant without a deadline holds it, and otherwise the earliest deadline, after the instant,
    /// at which a grant that holds it ends.
    /// </param>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>A task that completes when a read finds the resource released.</returns>
    /// <exception cref="ArgumentNullException">The path or the reading of a read is null.</exception>
    /// <exception cref="CoordinationException">A read failed.</exception>
    public ValueTask WaitForKeyAsync(
        string path,
        Func<ConsulKvRead, long, ulong?> held,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(held);

        var read = new ConsulRead { Consistent = true };

        return WaitAsync(path, read, held, cancellationToken);
    }

    /// <summary>
    /// Waits until a read of every key that starts with a prefix finds a resource released.
    /// </summary>
    /// <param name="prefix">The start of the paths of the resource's keys.</param>
    /// <param name="held">
    /// Reads what a read found, at an instant on the caller's clock as Unix milliseconds: null when the resource is
    /// released, 0 when grants without a deadline hold it, and otherwise the earliest deadline, after the instant, at
    /// which a grant that holds it ends.
    /// </param>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>A task that completes when a read finds the resource released.</returns>
    /// <exception cref="ArgumentNullException">The prefix or the reading of a read is null.</exception>
    /// <exception cref="CoordinationException">A read failed.</exception>
    public ValueTask WaitForKeysAsync(
        string prefix,
        Func<ConsulKvRead, long, ulong?> held,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(prefix);
        ArgumentNullException.ThrowIfNull(held);

        var read = new ConsulRead { Recurse = true, Consistent = true };

        return WaitAsync(prefix, read, held, cancellationToken);
    }

    /// <summary>
    /// Reads a path consistently, then reads it again until a read finds the resource released: in a blocking read
    /// from the last read's index, and consistently again once the earliest deadline it found has passed.
    /// </summary>
    /// <param name="path">The path that the reads read.</param>
    /// <param name="consistent">The consistent read of the path.</param>
    /// <param name="held">Reads whether, and until when, what a read found holds the resource.</param>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>A task that completes when a read finds the resource released.</returns>
    /// <exception cref="CoordinationException">A read failed.</exception>
    private async ValueTask WaitAsync(
        string path,
        ConsulRead consistent,
        Func<ConsulKvRead, long, ulong?> held,
        CancellationToken cancellationToken
    )
    {
        var found = await Server
            .ReadAsync(path, consistent, cancellationToken)
            .ConfigureAwait(false);
        while (true)
        {
            var now = ConsulDeadline.Now(Time);
            if (held(found, now) is not { } deadline)
            {
                return;
            }

            var blocking = consistent with { Consistent = false, WaitIndex = found.Index };
            if (deadline == 0)
            {
                found = await Server
                    .ReadAsync(path, blocking, cancellationToken)
                    .ConfigureAwait(false);
                continue;
            }

            var changed = await ReadBeforeAsync(path, blocking, deadline, cancellationToken)
                .ConfigureAwait(false);

            // The deadline passed before the keys changed: a consistent read finds them as they are now.
            found = changed
                ?? await Server
                    .ReadAsync(path, consistent, cancellationToken)
                    .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Reads a path in a blocking read, and gives the read up when a deadline passes first on the caller's clock, or
    /// the longest timer of a wait ends first.
    /// </summary>
    /// <param name="path">The path that the read reads.</param>
    /// <param name="blocking">The blocking read of the path.</param>
    /// <param name="deadline">The earliest deadline that the last read found, as Unix milliseconds.</param>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>What the blocking read found, or null when the deadline passed, or the timer ended, first.</returns>
    /// <exception cref="OperationCanceledException">The token is canceled.</exception>
    /// <exception cref="CoordinationException">The read failed.</exception>
    private async ValueTask<ConsulKvRead?> ReadBeforeAsync(
        string path,
        ConsulRead blocking,
        ulong deadline,
        CancellationToken cancellationToken
    )
    {
        // The timer starts before the read, so a clock that moves while the read waits always ends it. For a deadline
        // too far away for one timer, it ends sooner, and the wait reads the keys again as if the deadline had passed.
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
