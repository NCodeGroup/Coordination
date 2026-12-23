// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.CompilerServices;
using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Watches;

namespace NCode.Coordination.Consul.Records;

/// <summary>
/// The record watches of the Consul provider: a watch takes the answers of the blocking reads that the provider's
/// watches of its record's key, or of the records under its prefix, share, and delivers what each answer changed;
/// Consul keeps no history, so every watch starts with a resync.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <param name="watches">What the watches of the provider share.</param>
/// <exception cref="ArgumentNullException">The store or what the watches share is null.</exception>
// ADR-1014 rule 4 and ADR-1043 rules 2, 4, 8 and 9.
internal sealed class ConsulRecordWatchService(ConsulStore store, ConsulWatches watches)
    : IRecordWatchService
{
    /// <summary>
    /// Gets what the services of the primitives share.
    /// </summary>
    private ConsulStore Store { get; } = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>
    /// Gets what the watches of the provider share.
    /// </summary>
    private ConsulWatches Watches { get; } =
        watches ?? throw new ArgumentNullException(nameof(watches));

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    private ConsulKeys Keys => Store.Keys;

    /// <summary>
    /// Gets the clock that the deadlines are measured on.
    /// </summary>
    private TimeProvider Time => Store.Time;

    /// <inheritdoc />
    /// <remarks>
    /// Consul keeps no history, so the watch starts with a resync at a consistent read of the record's key whatever
    /// revision it is given. It then takes the answers of the blocking reads that the provider's watches of the key
    /// share, and goes on once the record's deadline passes on the provider's clock, so a record that expires is
    /// delivered as a deletion.
    /// </remarks>
    public IAsyncEnumerable<RecordChange> WatchKeyAsync(
        CoordinationKey key,
        Revision? after,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ConsulCall.Check(options, cancellationToken);

        var path = Keys.ForKey(key, ConsulKeys.Records);
        var cursor = Watches.OpenKey(path);

        return WatchCoreAsync(cursor, key.Keyspace, cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The watch covers the records that a listing of the prefix reads. Consul keeps no history, so the watch starts
    /// with a resync at a consistent read of them whatever revision it is given. It then takes the answers of the
    /// blocking reads that the provider's watches of the prefix share, and goes on once the earliest of their
    /// deadlines passes on the provider's clock, so a record that expires is delivered as a deletion.
    /// </remarks>
    public IAsyncEnumerable<RecordChange> WatchPrefixAsync(
        CoordinationKey prefix,
        Revision? after,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(prefix);
        ConsulCall.Check(options, cancellationToken);

        // A prefix's partition depth doesn't narrow a listing, so the watch reads the path of the prefix at depth 0, as
        // a listing does.
        var unpartitioned = prefix with { PartitionDepth = 0 };
        var path = Keys.ForKey(unpartitioned, ConsulKeys.Records);
        var cursor = Watches.OpenPrefix(path);

        return WatchCoreAsync(cursor, prefix.Keyspace, cancellationToken);
    }

    /// <summary>
    /// Streams the changes of a watch: a resync at its first read, then the changes that each later answer, or the
    /// passing of a deadline, brings, and a resync whenever Consul's index goes backwards.
    /// </summary>
    /// <param name="cursor">The cursor of the watch's reads.</param>
    /// <param name="keyspace">The keyspace of the records.</param>
    /// <param name="cancellationToken">The token that cancels the stream.</param>
    /// <returns>A stream of changes.</returns>
    private async IAsyncEnumerable<RecordChange> WatchCoreAsync(
        ConsulWatchCursor cursor,
        Keyspace keyspace,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        // The stream leaves the loop of its key or prefix once it ends.
        using var disposal = cursor;
        var view = new ConsulRecordView(keyspace);
        var latest = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
        var started = ConsulDeadline.Now(Time);

        yield return view.Resync(latest, started);

        while (true)
        {
            var answer = await cursor
                .NextBeforeAsync(view.Deadline, cancellationToken)
                .ConfigureAwait(false);
            var now = ConsulDeadline.Now(Time);
            if (answer is { Reset: true })
            {
                latest = answer.Read;
                yield return view.Resync(latest, now);
                continue;
            }

            // A deadline that passed first moves the view on from the last answer, read again at the new instant.
            latest = answer?.Read ?? latest;
            var changes = view.Advance(latest, now);
            foreach (var change in changes)
            {
                yield return change;
            }
        }
    }
}
