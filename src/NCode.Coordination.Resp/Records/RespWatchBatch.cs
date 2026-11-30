// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Resp.Keys;
using NCode.Coordination.Resp.Server;

namespace NCode.Coordination.Resp.Records;

// The batch of ADR-1052.
/// <summary>
/// The changes of the events a record watch takes from its queue at once, in order, and the keys they write.
/// </summary>
/// <param name="keyspace">The keyspace of the watch.</param>
/// <param name="matches">Tells whether the watch covers a record's key.</param>
internal sealed class RespWatchBatch(Keyspace keyspace, Func<CoordinationKey, bool> matches)
{
    /// <summary>
    /// The most messages a batch takes, the number of signals a subscription's queue holds.
    /// </summary>
    public const int MaxMessages = RespChannelFeed.Capacity;

    /// <summary>
    /// Decodes the name of a record on a watch line to its key.
    /// </summary>
    /// <param name="keyspace">The keyspace of the record.</param>
    /// <param name="name">The name on the line.</param>
    /// <returns>The key, or null when the name is not one the provider wrote.</returns>
    private static CoordinationKey? TryDecode(Keyspace keyspace, string name)
    {
        try
        {
            return RespKeys.DecodeName(keyspace, name);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Gets the keyspace of the watch.
    /// </summary>
    private Keyspace Keyspace { get; } =
        keyspace ?? throw new ArgumentNullException(nameof(keyspace));

    /// <summary>
    /// Gets the function that tells whether the watch covers a record's key.
    /// </summary>
    private Func<CoordinationKey, bool> Matches { get; } =
        matches ?? throw new ArgumentNullException(nameof(matches));

    /// <summary>
    /// Gets the list that holds the covered changes of the batch's messages, in order,
    /// which <see cref="Changes" /> exposes.
    /// </summary>
    private List<RespWatchChange> ChangeList { get; } = [];

    /// <summary>
    /// Gets the revision of the last write of each key the batch writes.
    /// </summary>
    private Dictionary<CoordinationKey, Revision> LastWrites { get; } = [];

    /// <summary>
    /// Gets the keys the batch writes, in the order of their first write.
    /// </summary>
    private List<CoordinationKey> WrittenKeys { get; } = [];

    /// <summary>
    /// Gets the covered changes of the batch's messages, in order.
    /// </summary>
    public IReadOnlyList<RespWatchChange> Changes => ChangeList;

    /// <summary>
    /// Gets the number of messages the batch took.
    /// </summary>
    public int MessageCount { get; private set; }

    /// <summary>
    /// Gets the number of distinct covered keys the batch writes.
    /// </summary>
    public int WrittenKeyCount => WrittenKeys.Count;

    /// <summary>
    /// Gets a value indicating whether a message of the batch was malformed or named a record the provider did not
    /// write, so that the watch may have missed a change.
    /// </summary>
    public bool InDoubt { get; private set; }

    /// <summary>
    /// Adds the covered changes of a message to the batch.
    /// </summary>
    /// <param name="item">The message item that the channel reader yielded.</param>
    /// <exception cref="ArgumentException">The item is a resync.</exception>
    public void Add(RespChannelItem item)
    {
        if (item.IsResync)
        {
            throw new ArgumentException("A batch takes messages only.", nameof(item));
        }

        MessageCount++;

        var revision = new Revision(item.Number);
        if (!RespWatchLine.TryParse(item.Message, out var lines))
        {
            InDoubt = true;
            return;
        }

        foreach (var line in lines)
        {
            if (line.Kind is not ('w' or 'd'))
            {
                continue;
            }

            var key = TryDecode(Keyspace, line.Name);
            if (key is null)
            {
                InDoubt = true;
                continue;
            }

            if (!Matches(key))
            {
                continue;
            }

            var change = new RespWatchChange(line.Kind, key, revision);
            ChangeList.Add(change);

            if (line.Kind == 'w')
            {
                if (LastWrites.TryAdd(key, revision))
                {
                    WrittenKeys.Add(key);
                }
                else
                {
                    LastWrites[key] = revision;
                }
            }
        }
    }

    /// <summary>
    /// Lists the keys the watch reads for the batch.
    /// </summary>
    /// <param name="held">The records the watch holds.</param>
    /// <returns>
    /// Each key the batch writes, once, in the order of its first write, except a key whose held record is at or above
    /// its last write in the batch.
    /// </returns>
    /// <exception cref="ArgumentNullException">The held records are null.</exception>
    public IReadOnlyList<CoordinationKey> KeysToRead(RespHeldRecords held)
    {
        ArgumentNullException.ThrowIfNull(held);

        var keys = new List<CoordinationKey>(WrittenKeys.Count);
        foreach (var key in WrittenKeys)
        {
            if (!held.Covers(key, LastWrites[key]))
            {
                keys.Add(key);
            }
        }

        return keys;
    }
}
