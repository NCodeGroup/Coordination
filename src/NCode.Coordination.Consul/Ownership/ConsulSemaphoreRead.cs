// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Ownership;

/// <summary>
/// What one recursive read of a semaphore's keys found: the key that holds its capacity, and its slots, each a grant's
/// key named by the slot's index, live or past its deadline.
/// </summary>
// ADR-1042 rule 6.
internal sealed class ConsulSemaphoreRead
{
    /// <summary>
    /// The name of the key that holds a semaphore's capacity, among the keys that the semaphore keeps.
    /// </summary>
    public const string CapacityName = "capacity";

    /// <summary>
    /// Initializes a new instance of the <see cref="ConsulSemaphoreRead"/> class.
    /// </summary>
    /// <param name="live">The slots before their deadline, by their index.</param>
    /// <param name="expired">The slots past their deadline, by their index.</param>
    // A classic constructor, since a primary one can't be private: only Of builds a read, so it keeps the dictionaries
    // that Of fills and no caller holds.
    private ConsulSemaphoreRead(
        Dictionary<int, ConsulKvEntry> live,
        Dictionary<int, ConsulKvEntry> expired
    )
    {
        Live = live;
        Expired = expired;
    }

    /// <summary>
    /// Gets the key that holds the semaphore's capacity, or null when it is absent.
    /// </summary>
    public ConsulKvEntry? CapacityKey { get; private init; }

    /// <summary>
    /// Gets the capacity that the key of the capacity holds, or 0 when it is absent.
    /// </summary>
    public long Capacity { get; private init; }

    /// <summary>
    /// Gets the number of slots before their deadline.
    /// </summary>
    public int LiveCount => Live.Count;

    /// <summary>
    /// Gets the slots before their deadline, by their index.
    /// </summary>
    private Dictionary<int, ConsulKvEntry> Live { get; }

    /// <summary>
    /// Gets the slots past their deadline, by their index.
    /// </summary>
    private Dictionary<int, ConsulKvEntry> Expired { get; }

    /// <summary>
    /// Returns the name of a slot among the keys that a semaphore keeps.
    /// </summary>
    /// <param name="slot">The slot's index.</param>
    /// <returns>The index in invariant decimal.</returns>
    public static string SlotName(int slot) => slot.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Reads what one recursive read of a semaphore's keys found.
    /// </summary>
    /// <param name="found">What the read found.</param>
    /// <param name="ownKeys">The start of the paths of the keys that the semaphore keeps, which the read read.</param>
    /// <param name="now">The instant that the attempt read, as Unix milliseconds.</param>
    /// <returns>The semaphore's capacity and slots.</returns>
    /// <exception cref="ArgumentNullException">What the read found, or the start of the paths, is null.</exception>
    /// <exception cref="CoordinationException">
    /// A key isn't one the provider writes for a semaphore, or the key of the capacity holds a value that the provider
    /// didn't write, with code <c>unavailable</c> and the outcome known.
    /// </exception>
    public static ConsulSemaphoreRead Of(ConsulKvRead found, string ownKeys, long now)
    {
        ArgumentNullException.ThrowIfNull(found);
        ArgumentNullException.ThrowIfNull(ownKeys);

        var count = found.Entries.Length;
        var live = new Dictionary<int, ConsulKvEntry>(count);
        var expired = new Dictionary<int, ConsulKvEntry>(count);
        ConsulKvEntry? capacityKey = null;
        long capacity = 0;
        foreach (var entry in found.Entries)
        {
            var name = NameOf(entry, ownKeys);
            if (name == CapacityName)
            {
                capacityKey = entry;
                capacity = CapacityOf(entry);
                continue;
            }

            var slot = SlotOf(name);
            var slots = ConsulDeadline.IsPast(entry.Flags, now) ? expired : live;
            slots[slot] = entry;
        }

        return new ConsulSemaphoreRead(live, expired)
        {
            CapacityKey = capacityKey,
            Capacity = capacity,
        };
    }

    /// <summary>
    /// Returns the slot before its deadline that a session holds.
    /// </summary>
    /// <param name="session">The session's ID in Consul.</param>
    /// <returns>The slot's index and key, or null when the session holds none.</returns>
    public (int Slot, ConsulKvEntry Entry)? HeldBy(string session)
    {
        foreach (var (slot, entry) in Live)
        {
            if (string.Equals(entry.Session, session, StringComparison.Ordinal))
            {
                return (slot, entry);
            }
        }

        return null;
    }

    /// <summary>
    /// Returns the key of a slot past its deadline, which a new grant replaces by its index.
    /// </summary>
    /// <param name="slot">The slot's index.</param>
    /// <returns>The slot's key, or null when no slot of the index is past its deadline.</returns>
    public ConsulKvEntry? ExpiredAt(int slot) => Expired.GetValueOrDefault(slot);

    /// <summary>
    /// Returns the lowest slot below a capacity that no live grant holds.
    /// </summary>
    /// <param name="capacity">The capacity.</param>
    /// <returns>The slot's index, or null when a live grant holds each slot below the capacity.</returns>
    public int? LowestFree(int capacity)
    {
        for (var slot = 0; slot < capacity; slot++)
        {
            if (!Live.ContainsKey(slot))
            {
                return slot;
            }
        }

        return null;
    }

    /// <summary>
    /// Reads whether, and until when, the semaphore is full.
    /// </summary>
    /// <returns>
    /// Null when no key holds its capacity or fewer live grants hold slots than its capacity; otherwise the earliest
    /// deadline of a live slot, or 0 when sessions hold every live slot.
    /// </returns>
    public ulong? HeldUntil()
    {
        if (CapacityKey is null || LiveCount < Capacity)
        {
            return null;
        }

        ulong earliest = 0;
        foreach (var entry in Live.Values)
        {
            if (entry.Flags != 0 && (earliest == 0 || entry.Flags < earliest))
            {
                earliest = entry.Flags;
            }
        }

        return earliest;
    }

    /// <summary>
    /// Returns the name of a key among the keys that a semaphore keeps.
    /// </summary>
    /// <param name="entry">The key as the read found it.</param>
    /// <param name="ownKeys">The start of the paths of the keys that the semaphore keeps.</param>
    /// <returns>The part of the key's path after the start and before its last "/".</returns>
    /// <exception cref="CoordinationException">
    /// The key's path doesn't start with the start or doesn't end in "/": <c>unavailable</c> and not applied.
    /// </exception>
    private static string NameOf(ConsulKvEntry entry, string ownKeys)
    {
        var path = entry.Key;
        if (
            path is null
            || path.Length <= ownKeys.Length + 1
            || !path.StartsWith(ownKeys, StringComparison.Ordinal)
            || !path.EndsWith('/')
        )
        {
            throw ConsulStates.Unreadable(null);
        }

        return path[ownKeys.Length..^1];
    }

    /// <summary>
    /// Reads the capacity that the key of a semaphore's capacity holds.
    /// </summary>
    /// <param name="entry">The key as the read found it.</param>
    /// <returns>The capacity, from 1 to the largest capacity.</returns>
    /// <exception cref="CoordinationException">
    /// The value isn't one the provider wrote, or its count is no capacity: <c>unavailable</c> and not applied.
    /// </exception>
    private static long CapacityOf(ConsulKvEntry entry)
    {
        var capacity = ConsulStates.CountOf(entry);
        if (capacity is < 1 or > CoordinationLimits.MaxSemaphoreCapacity)
        {
            throw ConsulStates.Unreadable(null);
        }

        return capacity;
    }

    /// <summary>
    /// Reads the index of a slot from its name.
    /// </summary>
    /// <param name="name">The name of the slot's key.</param>
    /// <returns>The slot's index, below the largest capacity.</returns>
    /// <exception cref="CoordinationException">
    /// The name isn't an index as the provider writes one: <c>unavailable</c> and not applied.
    /// </exception>
    private static int SlotOf(string name)
    {
        var parsed = int.TryParse(
            name,
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var slot
        );
        if (!parsed || slot >= CoordinationLimits.MaxSemaphoreCapacity)
        {
            throw ConsulStates.Unreadable(null);
        }

        var written = SlotName(slot);
        if (!string.Equals(written, name, StringComparison.Ordinal))
        {
            throw ConsulStates.Unreadable(null);
        }

        return slot;
    }
}
