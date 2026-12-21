// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Watches;

/// <summary>
/// What a watch hands its reader: the changes of one response of etcd, in revision order, or the news that the watch
/// can't go on from its revision, since etcd compacted it, a response was longer than the limit or a change came
/// without its key, which ends the watch.
/// </summary>
internal sealed class EtcdWatchBatch
{
    /// <summary>
    /// Gets the batch that tells that the watch can't go on from its revision.
    /// </summary>
    public static EtcdWatchBatch Resync { get; } = new([], true);

    /// <summary>
    /// Creates the batch of the changes of one response.
    /// </summary>
    /// <param name="events">The changes, at least one.</param>
    /// <returns>The batch.</returns>
    /// <exception cref="ArgumentNullException">The changes are null.</exception>
    /// <exception cref="ArgumentException">There is no change.</exception>
    public static EtcdWatchBatch Of(EtcdWatchEvent[] events)
    {
        ArgumentNullException.ThrowIfNull(events);

        if (events.Length == 0)
        {
            throw new ArgumentException("A batch holds at least one change.", nameof(events));
        }

        return new EtcdWatchBatch(events, false);
    }

    /// <summary>
    /// Creates a batch.
    /// </summary>
    /// <param name="events">The changes.</param>
    /// <param name="isResync">True when the watch can't go on from its revision.</param>
    private EtcdWatchBatch(EtcdWatchEvent[] events, bool isResync)
    {
        Events = events;
        IsResync = isResync;
    }

    /// <summary>
    /// Gets the changes, in revision order, empty for <see cref="Resync"/>.
    /// </summary>
    public EtcdWatchEvent[] Events { get; }

    /// <summary>
    /// Gets a value indicating whether the watch can't go on from its revision, so the reader reads the keys again,
    /// resyncs and starts a new watch.
    /// </summary>
    public bool IsResync { get; }
}
