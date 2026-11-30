// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Resp.Records;

// The rules of ADR-1045.
/// <summary>
/// The records a watch read at a later revision than their event's, each kept until the watch reaches its revision.
/// </summary>
internal sealed class RespHeldRecords
{
    /// <summary>
    /// Gets the held records by their keys.
    /// </summary>
    private Dictionary<CoordinationKey, StoredRecord> Records { get; } = [];

    /// <summary>
    /// Takes the record held for a key when the watch reaches the event of a write to it.
    /// </summary>
    /// <param name="key">The key of the written record.</param>
    /// <param name="revision">The revision of the event.</param>
    /// <param name="record">
    /// The record held at the event's revision, which this method removes, or null when no record is delivered.
    /// </param>
    /// <returns>
    /// False when the event needs a read, because nothing is held for the key or what is held is below the event's
    /// revision, which this method removes; otherwise true, with no record when the held one is above the event's
    /// revision, which this method keeps.
    /// </returns>
    public bool TryTake(CoordinationKey key, Revision revision, out StoredRecord? record)
    {
        record = null;

        if (!Records.TryGetValue(key, out var held))
        {
            return false;
        }

        if (held.Revision > revision)
        {
            return true;
        }

        Records.Remove(key);

        if (held.Revision == revision)
        {
            record = held;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Tells whether the record held for a key is at or above a revision, so that the writes of the key up to that
    /// revision need no read.
    /// </summary>
    /// <param name="key">The key of the written record.</param>
    /// <param name="revision">The revision of the last write of the key that needs no read.</param>
    /// <returns>True when a record is held for the key at or above the revision; otherwise false.</returns>
    public bool Covers(CoordinationKey key, Revision revision) =>
        Records.TryGetValue(key, out var held) && held.Revision >= revision;

    /// <summary>
    /// Keeps a record under its key, replacing the one held for it.
    /// </summary>
    /// <param name="record">The record that the watch read at a later revision than its event's.</param>
    public void Hold(StoredRecord record)
    {
        Records[record.Key] = record;
    }

    /// <summary>
    /// Removes the record held for a key when the watch reaches a delete of the key.
    /// </summary>
    /// <param name="key">The key of the deleted record.</param>
    /// <param name="revision">The revision of the delete.</param>
    public void Drop(CoordinationKey key, Revision revision)
    {
        if (Records.TryGetValue(key, out var held) && held.Revision <= revision)
        {
            Records.Remove(key);
        }
    }

    /// <summary>
    /// Removes every held record, as a resync does.
    /// </summary>
    public void Clear()
    {
        Records.Clear();
    }
}
