// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Watches;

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
    /// Gets what the services of the primitives share.
    /// </summary>
    private ConsulStore Store { get; } = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>
    /// Gets the reads that a deadline cuts short.
    /// </summary>
    private ConsulTimedRead Reads { get; } = new(store);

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

            var changed = await Reads
                .ReadBeforeAsync(path, blocking, deadline, cancellationToken)
                .ConfigureAwait(false);

            // The deadline passed before the keys changed: a consistent read finds them as they are now.
            found = changed
                ?? await Server
                    .ReadAsync(path, consistent, cancellationToken)
                    .ConfigureAwait(false);
        }
    }
}
