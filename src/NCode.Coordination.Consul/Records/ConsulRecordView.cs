// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Values;

namespace NCode.Coordination.Consul.Records;

/// <summary>
/// The records that a watch of a key or of a prefix holds: the live records of its last read, by their paths, which
/// each later read moves to the records it found, with the changes that lead there.
/// </summary>
/// <param name="keyspace">The keyspace of the records.</param>
/// <exception cref="ArgumentNullException">The keyspace is null.</exception>
// ADR-1014 rule 4 and ADR-1043 rule 4.
internal sealed class ConsulRecordView(Keyspace keyspace)
{
    /// <summary>
    /// Gets the keyspace of the records.
    /// </summary>
    private Keyspace Keyspace { get; } =
        keyspace ?? throw new ArgumentNullException(nameof(keyspace));

    /// <summary>
    /// Gets or sets the live records of the last read, by their paths.
    /// </summary>
    private Dictionary<string, StoredRecord> Records { get; set; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets the earliest deadline of a live record of the last read, as Unix milliseconds, or 0 when none has one.
    /// </summary>
    public ulong Deadline { get; private set; }

    /// <summary>
    /// Replaces the records with the live records of a read, as a watch does when it starts or when it may have missed
    /// a change.
    /// </summary>
    /// <param name="found">The read.</param>
    /// <param name="now">The instant on the caller's clock, as Unix milliseconds.</param>
    /// <returns>The resync at the read's revision.</returns>
    /// <exception cref="ArgumentNullException">The read is null.</exception>
    /// <exception cref="CoordinationException">
    /// A key names no path, or a value isn't one the provider wrote, with code <c>unavailable</c> and the outcome
    /// known.
    /// </exception>
    public RecordChange Resync(ConsulKvRead found, long now)
    {
        ArgumentNullException.ThrowIfNull(found);

        // With no record held, every live record of the read is read as written.
        Records = new Dictionary<string, StoredRecord>(StringComparer.Ordinal);
        _ = Move(found, now);
        var revision = ConsulRecords.RevisionOf(found);

        return RecordChange.Resync(revision);
    }

    /// <summary>
    /// Moves the records to the live records of a read, and returns the changes that lead there: each record written
    /// since the last read, at its own revision, then a record gone since, at the read's revision. When those can't be
    /// told apart in revision order, because two records share a revision, more than one record is gone, or a record
    /// is gone at a revision no later than a write's, it returns one resync at the read's revision instead.
    /// </summary>
    /// <param name="found">The read, which may be the last read again once a deadline has passed.</param>
    /// <param name="now">The instant on the caller's clock, as Unix milliseconds.</param>
    /// <returns>The changes, in revision order, or one resync.</returns>
    /// <exception cref="ArgumentNullException">The read is null.</exception>
    /// <exception cref="CoordinationException">
    /// A key names no path, or a value isn't one the provider wrote, with code <c>unavailable</c> and the outcome
    /// known.
    /// </exception>
    public ImmutableArray<RecordChange> Advance(ConsulKvRead found, long now)
    {
        ArgumentNullException.ThrowIfNull(found);

        var previous = Records;
        var written = Move(found, now);
        List<StoredRecord> deleted = new(previous.Count);
        foreach (var (path, record) in previous)
        {
            if (!Records.ContainsKey(path))
            {
                deleted.Add(record);
            }
        }

        var revision = ConsulRecords.RevisionOf(found);
        if (!InOrder(written, deleted, revision))
        {
            return [RecordChange.Resync(revision)];
        }

        var changes = ImmutableArray.CreateBuilder<RecordChange>(written.Count + deleted.Count);
        foreach (var record in written)
        {
            var change = RecordChange.Written(record);
            changes.Add(change);
        }

        foreach (var record in deleted)
        {
            var change = RecordChange.Deleted(record.Key, revision);
            changes.Add(change);
        }

        return changes.MoveToImmutable();
    }

    /// <summary>
    /// Returns whether the changes of a read can be told apart in revision order: the written records' revisions rise,
    /// at most one record is gone, and the read's revision is past every write's.
    /// </summary>
    /// <param name="written">The records written since the last read, by revision.</param>
    /// <param name="deleted">The records gone since the last read.</param>
    /// <param name="revision">The read's revision.</param>
    /// <returns>True when the changes can be delivered in revision order.</returns>
    private static bool InOrder(
        List<StoredRecord> written,
        List<StoredRecord> deleted,
        Revision revision
    )
    {
        for (var position = 1; position < written.Count; position++)
        {
            if (written[position].Revision <= written[position - 1].Revision)
            {
                return false;
            }
        }

        if (deleted.Count == 0)
        {
            return true;
        }

        return deleted.Count == 1 && (written.Count == 0 || revision > written[^1].Revision);
    }

    /// <summary>
    /// Takes the live records of a read as the records, reading again only those written since the last read, and the
    /// earliest of their deadlines.
    /// </summary>
    /// <param name="found">The read.</param>
    /// <param name="now">The instant on the caller's clock, as Unix milliseconds.</param>
    /// <returns>The records written since the last read, by revision.</returns>
    /// <exception cref="CoordinationException">
    /// A key names no path, or a value isn't one the provider wrote.
    /// </exception>
    private List<StoredRecord> Move(ConsulKvRead found, long now)
    {
        var live = new Dictionary<string, StoredRecord>(
            found.Entries.Length,
            StringComparer.Ordinal
        );
        List<StoredRecord> written = new(found.Entries.Length);
        ulong deadline = 0;
        foreach (var entry in found.Entries)
        {
            // Consul names every key it lists, so an entry without a path isn't one the provider wrote.
            if (entry.Key is not { } path)
            {
                throw ConsulStates.Unreadable(null);
            }

            if (ConsulDeadline.IsPast(entry.Flags, now))
            {
                continue;
            }

            if (entry.Flags != 0 && (deadline == 0 || entry.Flags < deadline))
            {
                deadline = entry.Flags;
            }

            var revision = ConsulRecords.RevisionOf(entry.ModifyIndex);
            if (!Records.TryGetValue(path, out var record) || record.Revision != revision)
            {
                record = ConsulRecords.RecordOf(Keyspace, entry);
                written.Add(record);
            }

            live[path] = record;
        }

        written.Sort(static (left, right) => left.Revision.CompareTo(right.Revision));
        Records = live;
        Deadline = deadline;

        return written;
    }
}
