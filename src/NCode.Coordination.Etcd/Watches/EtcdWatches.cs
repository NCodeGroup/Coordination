// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using NCode.Coordination.Etcd.Records;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Watches;

/// <summary>
/// The provider's etcd watches: each reads a range of keys from a revision, on the one stream that every watch of the
/// range shares while the stream hasn't passed the watch's revision, or on a stream of its own, and a stream opens again
/// on the next endpoint from the revision after the last change it delivered whenever it breaks.
/// </summary>
/// <param name="server">The seam to etcd.</param>
/// <param name="time">The clock that the checks and the pauses between two openings run on.</param>
/// <param name="logger">The logger of the failures the watches go on from.</param>
/// <exception cref="ArgumentNullException">The server, the clock or the logger is null.</exception>
// ADR-1051 rules 2, 5 and 9, and ADR-1056.
internal sealed class EtcdWatches(EtcdServer server, TimeProvider time, ILogger<EtcdWatches> logger)
{
    /// <summary>
    /// Gets the seam to etcd.
    /// </summary>
    private EtcdServer Server { get; } = server ?? throw new ArgumentNullException(nameof(server));

    /// <summary>
    /// Gets the clock that the checks and the pauses run on.
    /// </summary>
    private TimeProvider Time { get; } = time ?? throw new ArgumentNullException(nameof(time));

    /// <summary>
    /// Gets the logger of the failures the watches go on from.
    /// </summary>
    private ILogger<EtcdWatches> Logger { get; } =
        logger ?? throw new ArgumentNullException(nameof(logger));

    /// <summary>
    /// Gets the lock that guards the shared streams.
    /// </summary>
    private Lock Gate { get; } = new();

    /// <summary>
    /// Gets the shared streams, one per range at most, by the key of their range.
    /// </summary>
    private Dictionary<string, EtcdWatchShare> Shares { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Watches a range of keys from a revision.
    /// </summary>
    /// <param name="range">The keys to watch.</param>
    /// <param name="start">The revision to watch from, inclusive, at least 1.</param>
    /// <param name="cancellationToken">The token that ends the watch.</param>
    /// <returns>
    /// The changes, a batch per response of etcd, in revision order; the stream ends after
    /// <see cref="EtcdWatchBatch.Resync"/>, when etcd compacted the revision it would resume from, a response was
    /// longer than the limit or a change came without its key.
    /// </returns>
    /// <exception cref="ArgumentNullException">The range is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The revision is below 1.</exception>
    public IAsyncEnumerable<EtcdWatchBatch> WatchAsync(
        EtcdWatchRange range,
        long start,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(range);
        ArgumentOutOfRangeException.ThrowIfLessThan(start, 1);

        return WatchCoreAsync(range, start, cancellationToken);
    }

    /// <summary>
    /// Reads a range of keys, as a watch of it does when it starts or after etcd compacted the revision it would
    /// resume from.
    /// </summary>
    /// <param name="range">The keys to read.</param>
    /// <param name="countOnly">True to read only how many keys the range holds, with the revision of the read.</param>
    /// <param name="cancellationToken">The token that cancels the read.</param>
    /// <returns>The answer of etcd.</returns>
    /// <exception cref="ArgumentNullException">The range is null.</exception>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public ValueTask<EtcdRangeResponse> ReadAsync(
        EtcdWatchRange range,
        bool countOnly,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(range);

        var request = new EtcdRangeRequest
        {
            Key = range.Key,
            RangeEnd = range.RangeEnd,
            CountOnly = countOnly,
        };
        return Server.RangeAsync(request, cancellationToken);
    }

    /// <summary>
    /// Reads whether a range holds a key, with a read of its count alone.
    /// </summary>
    /// <param name="range">The keys to read.</param>
    /// <param name="cancellationToken">The token that cancels the read.</param>
    /// <returns>The revision of the read when the range holds a key, or null when it holds none.</returns>
    /// <exception cref="ArgumentNullException">The range is null.</exception>
    /// <exception cref="CoordinationException">The request failed, or its answer holds no revision.</exception>
    public async ValueTask<long?> ReadPresentRevisionAsync(
        EtcdWatchRange range,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(range);

        var read = await ReadAsync(range, true, cancellationToken).ConfigureAwait(false);
        if (read.Count == 0)
        {
            return null;
        }

        var revision = EtcdRecordRequests.RevisionOf(read.Header, false);
        return revision.Value;
    }

    /// <summary>
    /// Waits until a key of a range is deleted: reads what the wait waits on, and while the read finds it, watches the
    /// range from the read's revision until a deletion, and reads again when the watch can't go on from its revision.
    /// </summary>
    /// <param name="range">The keys to watch.</param>
    /// <param name="read">
    /// Reads what the wait waits on: the revision of the read while there is something to wait for, or null once there
    /// is nothing.
    /// </param>
    /// <param name="cancellationToken">The token that ends the wait.</param>
    /// <returns>
    /// A task that completes once the read finds nothing to wait for or a key of the range is deleted.
    /// </returns>
    /// <exception cref="ArgumentNullException">The range or the read is null.</exception>
    /// <exception cref="CoordinationException">
    /// A read failed, or etcd refused the watch or ended it twice in a row.
    /// </exception>
    /// <exception cref="OperationCanceledException">The token is canceled.</exception>
    public async ValueTask WaitForDeletionAsync(
        EtcdWatchRange range,
        Func<CancellationToken, ValueTask<long?>> read,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(range);
        ArgumentNullException.ThrowIfNull(read);

        while (await read(cancellationToken).ConfigureAwait(false) is { } revision)
        {
            var deleted = await WatchForDeletionAsync(range, revision + 1, cancellationToken)
                .ConfigureAwait(false);
            if (deleted)
            {
                return;
            }
        }
    }

    /// <summary>
    /// Gets the key of a range in the registry of shared streams.
    /// </summary>
    /// <param name="range">The keys of the range.</param>
    /// <returns>The key, which two ranges of the same keys share.</returns>
    private static string KeyOf(EtcdWatchRange range)
    {
        var key = Convert.ToBase64String(range.Key);
        if (range.RangeEnd is not { } end)
        {
            return key;
        }

        var rangeEnd = Convert.ToBase64String(end);
        return key + " " + rangeEnd;
    }

    /// <summary>
    /// Gets the changes of a batch at a revision or later, which the batch holds in revision order.
    /// </summary>
    /// <param name="batch">The batch, not a resync.</param>
    /// <param name="next">The first revision the watch still needs.</param>
    /// <returns>The batch itself when every change is at the revision or later, a batch of those that are, or null.</returns>
    private static EtcdWatchBatch? Since(EtcdWatchBatch batch, long next)
    {
        var events = batch.Events;
        var first = 0;
        while (first < events.Length && (events[first].Kv?.ModRevision ?? 0) < next)
        {
            first++;
        }

        if (first == 0)
        {
            return batch;
        }

        if (first == events.Length)
        {
            return null;
        }

        var later = events[first..];
        return EtcdWatchBatch.Of(later);
    }

    /// <summary>
    /// Joins a watch to the shared stream of its range, which starts one when the range has none.
    /// </summary>
    /// <param name="range">The keys to watch.</param>
    /// <param name="start">The revision to watch from, inclusive.</param>
    /// <returns>
    /// The share and the watch's place in it, or null when the range's stream has passed the revision or is stopping.
    /// </returns>
    private (EtcdWatchShare Share, EtcdWatchSubscriber Subscriber)? Join(
        EtcdWatchRange range,
        long start
    )
    {
        var key = KeyOf(range);
        EtcdWatchShare share;
        EtcdWatchSubscriber? subscriber;

        // A lock block, so the stream starts once the lock is released, and the registry's lock covers only its shares.
        lock (Gate)
        {
            if (Shares.TryGetValue(key, out var held))
            {
                subscriber = held.TryJoin(start);
                return subscriber is null ? null : (held, subscriber);
            }

            var cursor = new EtcdWatchCursor(Server, Time, Logger, range, start);
            share = new EtcdWatchShare(cursor, key, Remove);
            subscriber = share.TryJoin(start);
            Shares.Add(key, share);
        }

        share.Start();
        return subscriber is null ? null : (share, subscriber);
    }

    /// <summary>
    /// Takes a share that stopped out of the registry, unless another share of its range took its place.
    /// </summary>
    /// <param name="share">The share.</param>
    private void Remove(EtcdWatchShare share)
    {
        using var scope = Gate.EnterScope();
        if (Shares.TryGetValue(share.Key, out var held) && ReferenceEquals(held, share))
        {
            Shares.Remove(share.Key);
        }
    }

    /// <summary>
    /// Streams the batches of one watch: from the shared stream of its range while the watch keeps up with it, then
    /// from a stream of its own from the revision after the last change it read.
    /// </summary>
    /// <param name="range">The keys to watch.</param>
    /// <param name="start">The revision to watch from, inclusive.</param>
    /// <param name="cancellationToken">The token that ends the watch.</param>
    /// <returns>A stream of batches.</returns>
    private async IAsyncEnumerable<EtcdWatchBatch> WatchCoreAsync(
        EtcdWatchRange range,
        long start,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        var next = start;
        if (Join(range, start) is var (share, subscriber))
        {
            try
            {
                var reader = subscriber.Reader;
                while (await reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    while (reader.TryRead(out var shared))
                    {
                        if (shared.IsResync)
                        {
                            yield return shared;
                            yield break;
                        }

                        if (Since(shared, next) is not { } batch)
                        {
                            continue;
                        }

                        next = (batch.Events[^1].Kv?.ModRevision ?? 0) + 1;
                        yield return batch;
                    }
                }
            }
            finally
            {
                await share.LeaveAsync(subscriber).ConfigureAwait(false);
            }

            subscriber.ThrowIfFailed();
        }

        var own = WatchOwnAsync(range, next, cancellationToken);
        await foreach (var batch in own.ConfigureAwait(false))
        {
            yield return batch;
        }
    }

    /// <summary>
    /// Streams the batches of one watch on a stream of its own.
    /// </summary>
    /// <param name="range">The keys to watch.</param>
    /// <param name="start">The revision to watch from, inclusive.</param>
    /// <param name="cancellationToken">The token that ends the watch.</param>
    /// <returns>A stream of batches.</returns>
    private async IAsyncEnumerable<EtcdWatchBatch> WatchOwnAsync(
        EtcdWatchRange range,
        long start,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var cursor = new EtcdWatchCursor(Server, Time, Logger, range, start);
        await using var disposal = cursor.ConfigureAwait(false);

        while (true)
        {
            var batch = await cursor.NextAsync(cancellationToken).ConfigureAwait(false);
            yield return batch;

            if (batch.IsResync)
            {
                yield break;
            }
        }
    }

    /// <summary>
    /// Watches a range of keys from a revision until a key of it is deleted.
    /// </summary>
    /// <param name="range">The keys to watch.</param>
    /// <param name="start">The revision to watch from, inclusive.</param>
    /// <param name="cancellationToken">The token that ends the watch.</param>
    /// <returns>True once a key is deleted; false when the watch can't go on from its revision.</returns>
    private async ValueTask<bool> WatchForDeletionAsync(
        EtcdWatchRange range,
        long start,
        CancellationToken cancellationToken
    )
    {
        // A wait ends at the first deletion, so it reads a stream of its own, which nothing reads past that deletion.
        var batches = WatchOwnAsync(range, start, cancellationToken);
        await foreach (var batch in batches.ConfigureAwait(false))
        {
            if (batch.IsResync)
            {
                return false;
            }

            foreach (var change in batch.Events)
            {
                if (change.IsDelete)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
