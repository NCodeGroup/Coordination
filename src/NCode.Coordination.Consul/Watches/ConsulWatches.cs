// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Logging;
using NCode.Coordination.Consul.Server;

namespace NCode.Coordination.Consul.Watches;

/// <summary>
/// What the watches of the provider share: the store, the clock that their pauses wait on, the logger of the failures
/// they go on from and the one loop of blocking reads of each key or prefix that a watch reads; it opens the cursor of
/// each watch.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <param name="pauses">The clock that the pauses between a loop's reads wait on.</param>
/// <param name="logger">The logger of the failures the watches go on from.</param>
/// <exception cref="ArgumentNullException">The store, the clock or the logger is null.</exception>
// ADR-1043 rules 2 and 8, and ADR-1059.
internal sealed class ConsulWatches(
    ConsulStore store,
    TimeProvider pauses,
    ILogger<ConsulWatches> logger
)
{
    /// <summary>
    /// Gets what the services of the primitives share.
    /// </summary>
    public ConsulStore Store { get; } = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>
    /// Gets the clock that the pauses between a loop's reads wait on.
    /// </summary>
    public TimeProvider Pauses { get; } = pauses ?? throw new ArgumentNullException(nameof(pauses));

    /// <summary>
    /// Gets the logger of the failures the watches go on from.
    /// </summary>
    public ILogger<ConsulWatches> Logger { get; } =
        logger ?? throw new ArgumentNullException(nameof(logger));

    /// <summary>
    /// Gets the lock that guards the loops and the count of the watches that read each.
    /// </summary>
    private Lock Gate { get; } = new();

    /// <summary>
    /// Gets the loops that watches read, one per path and kind of read at most.
    /// </summary>
    private Dictionary<ConsulWatchTarget, ConsulWatchLoop> Loops { get; } = [];

    /// <summary>
    /// Opens the cursor of a watch of one key.
    /// </summary>
    /// <param name="path">The key's path.</param>
    /// <returns>The cursor, which has read nothing yet.</returns>
    /// <exception cref="ArgumentNullException">The path is null.</exception>
    public ConsulWatchCursor OpenKey(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var read = new ConsulRead();

        return new ConsulWatchCursor(this, path, read);
    }

    /// <summary>
    /// Opens the cursor of a watch of every key that starts with a prefix.
    /// </summary>
    /// <param name="prefix">The prefix.</param>
    /// <returns>The cursor, which has read nothing yet.</returns>
    /// <exception cref="ArgumentNullException">The prefix is null.</exception>
    public ConsulWatchCursor OpenPrefix(string prefix)
    {
        ArgumentNullException.ThrowIfNull(prefix);

        var read = new ConsulRead { Recurse = true };

        return new ConsulWatchCursor(this, prefix, read);
    }

    /// <summary>
    /// Joins a watch to the loop of its key or prefix, which opens one from the watch's first read when there is none.
    /// </summary>
    /// <param name="target">The key or prefix that the watch reads, and how the reads ask Consul to answer.</param>
    /// <param name="opened">The watch's consistent read, the first answer of a loop it opens.</param>
    /// <returns>The loop, which the watch leaves with <see cref="Leave"/>.</returns>
    /// <exception cref="ArgumentNullException">The first read is null.</exception>
    public ConsulWatchLoop Join(ConsulWatchTarget target, ConsulKvRead opened)
    {
        ArgumentNullException.ThrowIfNull(opened);

        using var scope = Gate.EnterScope();
        if (!Loops.TryGetValue(target, out var loop))
        {
            loop = new ConsulWatchLoop(this, target, opened);
            Loops.Add(target, loop);
        }

        loop.Users++;

        return loop;
    }

    /// <summary>
    /// Takes a watch out of its loop, and stops the loop when it was the last.
    /// </summary>
    /// <param name="loop">The loop that the watch joined.</param>
    /// <exception cref="ArgumentNullException">The loop is null.</exception>
    public void Leave(ConsulWatchLoop loop)
    {
        ArgumentNullException.ThrowIfNull(loop);

        // A lock block, so the loop stops once the lock is released: the cancellation of its read runs callbacks.
        lock (Gate)
        {
            loop.Users--;
            if (loop.Users > 0)
            {
                return;
            }

            Loops.Remove(loop.Target);
        }

        loop.Stop();
    }
}
