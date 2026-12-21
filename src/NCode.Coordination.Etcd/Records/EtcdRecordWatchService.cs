// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.CompilerServices;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Watches;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Records;

/// <summary>
/// The record watches of the etcd provider: each is an etcd watch of the record's key, or of the range of the keys
/// under the prefix, from the revision after the one the subscriber names, or after a read's revision behind a resync.
/// </summary>
/// <param name="keys">The key encoding under the provider's prefix.</param>
/// <param name="watches">The watches that a record watch reads.</param>
/// <exception cref="ArgumentNullException">The keys or the watches is null.</exception>
// ADR-1014 rule 4 and ADR-1051 rules 4 and 5.
internal sealed class EtcdRecordWatchService(EtcdKeys keys, EtcdWatches watches)
    : IRecordWatchService
{
    /// <summary>
    /// Reads the change that one event of a watch of one record reports.
    /// </summary>
    /// <param name="key">The record's key.</param>
    /// <param name="change">The event.</param>
    /// <param name="written">The key as the event left it.</param>
    /// <returns>The written or deleted change.</returns>
    /// <exception cref="CoordinationException">The value is not a record envelope, which is unavailable.</exception>
    private static RecordChange ToKeyChange(
        CoordinationKey key,
        EtcdWatchEvent change,
        EtcdKeyValue written
    )
    {
        if (change.IsDelete)
        {
            var revision = new Revision(written.ModRevision);
            return RecordChange.Deleted(key, revision);
        }

        var record = EtcdRecordRequests.ReadRecord(key, written, false);
        return RecordChange.Written(record);
    }

    /// <summary>
    /// Reads the change that one event of a watch of a prefix reports, from the key's envelope, or from the envelope
    /// before a deletion.
    /// </summary>
    /// <param name="keyspace">The prefix's keyspace.</param>
    /// <param name="prefixKey">The etcd key of the prefix, which every watched key starts with.</param>
    /// <param name="change">The event.</param>
    /// <param name="written">The key as the event left it.</param>
    /// <returns>The written or deleted change, or null for a deletion whose envelope etcd no longer holds.</returns>
    /// <exception cref="CoordinationException">
    /// The key is outside the prefix or the value is not a record envelope, which is unavailable.
    /// </exception>
    private static RecordChange? ToPrefixChange(
        Keyspace keyspace,
        byte[] prefixKey,
        EtcdWatchEvent change,
        EtcdKeyValue written
    )
    {
        if (!change.IsDelete)
        {
            var record = EtcdRecordRequests.ReadListed(keyspace, prefixKey, written);
            return RecordChange.Written(record);
        }

        if (change.PrevKv is not { } previous)
        {
            return null;
        }

        var deleted = EtcdRecordRequests.ReadListed(keyspace, prefixKey, previous);
        var revision = new Revision(written.ModRevision);
        return RecordChange.Deleted(deleted.Key, revision);
    }

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    private EtcdKeys Keys { get; } = keys ?? throw new ArgumentNullException(nameof(keys));

    /// <summary>
    /// Gets the watches that a record watch reads.
    /// </summary>
    private EtcdWatches Watches { get; } =
        watches ?? throw new ArgumentNullException(nameof(watches));

    /// <inheritdoc />
    /// <remarks>
    /// The watch streams etcd's changes after <paramref name="after"/> while etcd still holds them; without a revision,
    /// or once etcd compacted the one it would resume from, it reads the key's revision and resyncs at it.
    /// </remarks>
    public IAsyncEnumerable<RecordChange> WatchKeyAsync(
        CoordinationKey key,
        Revision? after,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        EtcdCall.Check(options, cancellationToken);

        var name = Keys.ForKey(key, EtcdKeys.Records);
        var range = new EtcdWatchRange(name, null);

        return WatchCoreAsync(
            range,
            (change, written) => ToKeyChange(key, change, written),
            after,
            cancellationToken
        );
    }

    /// <inheritdoc />
    /// <remarks>
    /// The watch covers the keys a listing of the prefix reads. It streams etcd's changes after
    /// <paramref name="after"/> while etcd still holds them; without a revision, or once etcd compacted the one it
    /// would resume from, it reads the prefix's revision and resyncs at it. A deletion whose record etcd no longer
    /// holds the envelope of, to name its key, resyncs at its revision.
    /// </remarks>
    public IAsyncEnumerable<RecordChange> WatchPrefixAsync(
        CoordinationKey prefix,
        Revision? after,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(prefix);
        EtcdCall.Check(options, cancellationToken);

        // A prefix's partition depth doesn't narrow a listing, so the watch covers the range of the prefix's name at
        // depth 0, as a listing does.
        var unpartitioned = prefix with { PartitionDepth = 0 };
        var prefixKey = Keys.ForKey(unpartitioned, EtcdKeys.Records);
        var end = EtcdKeys.RangeEnd(prefixKey);
        var range = new EtcdWatchRange(prefixKey, end);
        var keyspace = prefix.Keyspace;

        return WatchCoreAsync(
            range,
            (change, written) => ToPrefixChange(keyspace, prefixKey, change, written),
            after,
            cancellationToken
        );
    }

    /// <summary>
    /// Streams the changes of a watch: a resync at a read's revision when there is no revision to start after or etcd
    /// compacted it, then each change after it in revision order.
    /// </summary>
    /// <param name="range">The keys to watch.</param>
    /// <param name="toChange">Reads the change that an event reports, or null when it can only be resynced.</param>
    /// <param name="after">The revision after which the subscriber wants the changes, or null for none.</param>
    /// <param name="cancellationToken">The token that cancels the stream.</param>
    /// <returns>A stream of changes.</returns>
    private async IAsyncEnumerable<RecordChange> WatchCoreAsync(
        EtcdWatchRange range,
        Func<EtcdWatchEvent, EtcdKeyValue, RecordChange?> toChange,
        Revision? after,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        long floor;
        if (after is { } from)
        {
            floor = from.Value;
        }
        else
        {
            var resync = await ReadRevisionAsync(range, cancellationToken).ConfigureAwait(false);
            floor = resync.Value;
            yield return RecordChange.Resync(resync);
        }

        while (true)
        {
            var batches = Watches.WatchAsync(range, floor + 1, cancellationToken);
            await foreach (var batch in batches.ConfigureAwait(false))
            {
                if (batch.IsCompacted)
                {
                    break;
                }

                foreach (var change in batch.Events)
                {
                    if (change.Kv is not { } written || written.ModRevision <= floor)
                    {
                        continue;
                    }

                    if (toChange(change, written) is { } read)
                    {
                        yield return read;
                        continue;
                    }

                    floor = written.ModRevision;
                    var missed = new Revision(floor);
                    yield return RecordChange.Resync(missed);
                }
            }

            var compacted = await ReadRevisionAsync(range, cancellationToken).ConfigureAwait(false);
            floor = compacted.Value;
            yield return RecordChange.Resync(compacted);
        }
    }

    /// <summary>
    /// Reads the revision of etcd, with a count of the watched keys, for a resync.
    /// </summary>
    /// <param name="range">The watched keys.</param>
    /// <param name="cancellationToken">The token that cancels the read.</param>
    /// <returns>The revision of the read.</returns>
    /// <exception cref="CoordinationException">The request failed, or its answer holds no revision.</exception>
    private async ValueTask<Revision> ReadRevisionAsync(
        EtcdWatchRange range,
        CancellationToken cancellationToken
    )
    {
        var read = await Watches.ReadAsync(range, true, cancellationToken).ConfigureAwait(false);

        return EtcdRecordRequests.RevisionOf(read.Header, false);
    }
}
