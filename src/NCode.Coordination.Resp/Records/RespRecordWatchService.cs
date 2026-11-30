// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using NCode.Coordination.Resp.Logging;
using NCode.Coordination.Resp.Server;

namespace NCode.Coordination.Resp.Records;

/// <summary>
/// The record watches of the RESP provider: each subscribes to its keyspace's watch channel, whose events carry the
/// keyspace's revision and the records each change wrote or deleted. With each event it waits for, a watch takes the
/// events already queued behind it and reads the records they wrote in one call. A record it reads at a later revision
/// than its event's is kept until the watch reaches that revision's event. It keeps no history, so every watch starts
/// with a resync.
/// </summary>
/// <param name="table">The record table that reads the keyspace's revision.</param>
/// <param name="records">The reader that reads the records a batch of events wrote.</param>
/// <param name="subscriptions">Opens the provider's subscriptions to numbered channels.</param>
/// <param name="logger">The logger that reports a read the watch could not make.</param>
/// <exception cref="ArgumentNullException">The table, the records, the subscriptions or the logger are null.</exception>
internal class RespRecordWatchService(
    RespRecordTable table,
    IRespRecordReader records,
    RespSubscriptions subscriptions,
    ILogger<RespRecordWatchService> logger
) : IRecordWatchService
{
    /// <summary>
    /// Adds the messages already queued to a batch until it is full, and returns the resync that ended it, or null.
    /// </summary>
    /// <param name="reader">The reader of the keyspace's watch channel.</param>
    /// <param name="batch">The batch to add the queued messages to.</param>
    /// <param name="cancellationToken">The token that cancels the stream.</param>
    /// <returns>The resync that ended the batch, or null when the batch ended another way.</returns>
    private static async ValueTask<RespChannelItem?> TakeQueuedAsync(
        RespChannelReader reader,
        RespWatchBatch batch,
        CancellationToken cancellationToken
    )
    {
        while (
            batch.MessageCount < RespWatchBatch.MaxMessages
            && batch.WrittenKeyCount < RespRecordService.MaxReadKeys
        )
        {
            var queued = await reader.TryReadQueuedAsync(cancellationToken).ConfigureAwait(false);
            if (queued is not { } next)
            {
                return null;
            }

            if (next.IsResync)
            {
                return next;
            }

            batch.Add(next);
        }

        return null;
    }

    /// <summary>
    /// Gets the record table that reads the keyspace's revision.
    /// </summary>
    private RespRecordTable Table { get; } =
        table ?? throw new ArgumentNullException(nameof(table));

    /// <summary>
    /// Gets the reader that reads the records a batch of events wrote.
    /// </summary>
    private IRespRecordReader Records { get; } =
        records ?? throw new ArgumentNullException(nameof(records));

    /// <summary>
    /// Gets the object that opens the provider's subscriptions to numbered channels.
    /// </summary>
    private RespSubscriptions Subscriptions { get; } =
        subscriptions ?? throw new ArgumentNullException(nameof(subscriptions));

    /// <summary>
    /// Gets the logger that reports a read the watch could not make.
    /// </summary>
    private ILogger<RespRecordWatchService> Logger { get; } =
        logger ?? throw new ArgumentNullException(nameof(logger));

    /// <inheritdoc />
    public IAsyncEnumerable<RecordChange> WatchKeyAsync(
        CoordinationKey key,
        Revision? after,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        RespCall.Check(options, cancellationToken);

        return WatchCoreAsync(key.Keyspace, key.Equals, cancellationToken);
    }

    /// <inheritdoc />
    public IAsyncEnumerable<RecordChange> WatchPrefixAsync(
        CoordinationKey prefix,
        Revision? after,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(prefix);
        RespCall.Check(options, cancellationToken);

        return WatchCoreAsync(prefix.Keyspace, prefix.IsPrefixOf, cancellationToken);
    }

    /// <summary>
    /// Reads the records of several keys, reporting a failure instead of throwing it so that a stream can survive it.
    /// </summary>
    /// <param name="keyspace">The keyspace of the keys.</param>
    /// <param name="keys">
    /// The keys to read, read in calls of at most <see cref="RespRecordService.MaxReadKeys" />.
    /// </param>
    /// <param name="cancellationToken">The token that cancels the read.</param>
    /// <returns>
    /// Whether every call succeeded, and the records the successful calls read by key, where a key that is absent has
    /// a null record and a key of a failed call has no entry.
    /// </returns>
    internal async ValueTask<(
        bool Read,
        IReadOnlyDictionary<CoordinationKey, StoredRecord?> Records
    )> TryReadManyAsync(
        Keyspace keyspace,
        IReadOnlyList<CoordinationKey> keys,
        CancellationToken cancellationToken
    )
    {
        var results = new Dictionary<CoordinationKey, StoredRecord?>(keys.Count);

        try
        {
            for (var start = 0; start < keys.Count; start += RespRecordService.MaxReadKeys)
            {
                var count = Math.Min(RespRecordService.MaxReadKeys, keys.Count - start);
                var slice = new List<CoordinationKey>(count);
                for (var index = start; index < start + count; index++)
                {
                    slice.Add(keys[index]);
                }

                var found = await Records
                    .ReadManyAsync(keyspace, slice, cancellationToken)
                    .ConfigureAwait(false);

                for (var index = 0; index < slice.Count; index++)
                {
                    results[slice[index]] = found[index];
                }
            }
        }
        catch (CoordinationException e)
        {
            Logger.WatchRecordReadFailed(e);

            return (false, results);
        }

        return (true, results);
    }

    /// <summary>
    /// Streams the changes of a watch: a resync at the start and after each gap, then each covered change in order.
    /// With each event it waits for, the watch takes the events already queued behind it and reads the records they
    /// wrote in one call. A record read at a later revision than its event's is kept until its own event, and then
    /// delivered without another read.
    /// </summary>
    /// <param name="keyspace">The keyspace to watch.</param>
    /// <param name="matches">Tells whether the watch covers a record's key.</param>
    /// <param name="cancellationToken">The token that cancels the stream.</param>
    /// <returns>A stream of changes.</returns>
    private async IAsyncEnumerable<RecordChange> WatchCoreAsync(
        Keyspace keyspace,
        Func<CoordinationKey, bool> matches,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var channel = RespRecordTable.WatchChannel(keyspace);
        var reader = await Subscriptions
            .OpenAsync(
                channel,
                token => Table.ReadWatchNumberAsync(keyspace, token),
                cancellationToken
            )
            .ConfigureAwait(false);

        await using var disposal = reader.ConfigureAwait(false);

        await foreach (
            var change in ReadChangesAsync(reader, keyspace, matches, cancellationToken)
                .ConfigureAwait(false)
        )
        {
            yield return change;
        }
    }

    /// <summary>
    /// Streams the changes a watch's channel reader yields: a resync at the start and after each gap, then each
    /// covered change in order, reading the records of each batch of events in one call.
    /// </summary>
    /// <param name="reader">The reader of the keyspace's watch channel.</param>
    /// <param name="keyspace">The keyspace to watch.</param>
    /// <param name="matches">Tells whether the watch covers a record's key.</param>
    /// <param name="cancellationToken">The token that cancels the stream.</param>
    /// <returns>A stream of changes.</returns>
    internal async IAsyncEnumerable<RecordChange> ReadChangesAsync(
        RespChannelReader reader,
        Keyspace keyspace,
        Func<CoordinationKey, bool> matches,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        // Records read at a later revision than their event's, delivered when the watch reaches that revision.
        var held = new RespHeldRecords();

        await foreach (var item in reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var revision = new Revision(item.Number);
            if (item.IsResync)
            {
                held.Clear();
                yield return RecordChange.Resync(revision);
                continue;
            }

            var batch = new RespWatchBatch(keyspace, matches);
            batch.Add(item);
            var closing = await TakeQueuedAsync(reader, batch, cancellationToken)
                .ConfigureAwait(false);

            if (batch.InDoubt)
            {
                reader.MarkInDoubt();
            }

            var keys = batch.KeysToRead(held);
            var (read, results) = await TryReadManyAsync(keyspace, keys, cancellationToken)
                .ConfigureAwait(false);
            if (!read)
            {
                reader.MarkInDoubt();
            }

            foreach (var change in batch.Changes)
            {
                if (change.Kind == 'd')
                {
                    held.Drop(change.Key, change.Revision);
                    yield return RecordChange.Deleted(change.Key, change.Revision);
                    continue;
                }

                if (held.TryTake(change.Key, change.Revision, out var taken))
                {
                    if (taken is not null)
                    {
                        yield return RecordChange.Written(taken);
                    }

                    continue;
                }

                if (!results.TryGetValue(change.Key, out var record) || record is null)
                {
                    continue;
                }

                if (record.Revision == change.Revision)
                {
                    yield return RecordChange.Written(record);
                }
                else if (record.Revision > change.Revision)
                {
                    held.Hold(record);
                }
            }

            if (closing is { } resync)
            {
                held.Clear();
                var closingRevision = new Revision(resync.Number);
                yield return RecordChange.Resync(closingRevision);
            }
        }
    }
}
