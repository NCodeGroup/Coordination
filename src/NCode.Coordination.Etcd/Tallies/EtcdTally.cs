// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Values;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Tallies;

/// <summary>
/// One counter or sequence while calls of this provider instance add to it: its names in etcd, the calls that claim
/// it, and its count as etcd last answered it.
/// </summary>
/// <param name="key">The key of the tally.</param>
/// <param name="keys">The key encoding under the provider's prefix.</param>
/// <param name="tag">The tag of the primitive's keys.</param>
/// <exception cref="ArgumentNullException">The key, the encoding or the tag is null.</exception>
/// <remarks>
/// The lock of the tallies guards <see cref="Claims"/> and <see cref="Group"/>. Only the group that holds the tally
/// reads and writes its count, and the lock hands the tally from one group to the next.
/// </remarks>
// ADR-1060 rules 1 and 2.
internal sealed class EtcdTally(CoordinationKey key, EtcdKeys keys, string tag)
{
    /// <summary>
    /// The bytes of one turn's own part of its key's name: the kind letter, the 22 characters of the token and the
    /// closing "/".
    /// </summary>
    private const int TurnNameBytes = 24;

    /// <summary>
    /// The most times that one request carries the name of a tally or of one of its turns: a write compares the
    /// tally and the first and last name of its turns, puts the tally and reads it again when a compare fails.
    /// </summary>
    private const int NamesPerRequest = 5;

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    private EtcdKeys Keys { get; } = keys ?? throw new ArgumentNullException(nameof(keys));

    /// <summary>
    /// Gets the tag of the primitive's keys.
    /// </summary>
    private string Tag { get; } = tag ?? throw new ArgumentNullException(nameof(tag));

    /// <summary>
    /// Gets the key of the tally.
    /// </summary>
    public CoordinationKey Key { get; } = key ?? throw new ArgumentNullException(nameof(key));

    /// <summary>
    /// Gets the etcd key of the tally.
    /// </summary>
    public byte[] Name { get; } = keys.ForKey(key, tag);

    /// <summary>
    /// Gets the start of the names of the turns that wait to write the tally.
    /// </summary>
    public byte[] TurnsStart { get; } = keys.ForOwnKeys(key, tag);

    /// <summary>
    /// Gets the end of the names of the turns that wait to write the tally, exclusive.
    /// </summary>
    public byte[] TurnsEnd => field ??= EtcdKeys.RangeEnd(TurnsStart);

    /// <summary>
    /// Gets or sets the number of calls, waiting or in a group, that add to the tally.
    /// </summary>
    public int Claims { get; set; }

    /// <summary>
    /// Gets or sets the group that holds the tally, or null while no group does.
    /// </summary>
    public EtcdTallyGroup? Group { get; set; }

    /// <summary>
    /// Gets a value indicating whether the count and the revision are known.
    /// </summary>
    public bool IsKnown { get; private set; }

    /// <summary>
    /// Gets the revision that last wrote the tally, or 0 when the tally is absent.
    /// </summary>
    public long Revision { get; private set; }

    /// <summary>
    /// Gets the count, which is 0 when the tally is absent.
    /// </summary>
    public long Count { get; private set; }

    /// <summary>
    /// Gets the most bytes of keys and values that one request carries for the tally.
    /// </summary>
    public long RequestBytes => field == 0 ? field = MeasureRequestBytes() : field;

    /// <summary>
    /// Returns the name of one of the turns that wait to write the tally.
    /// </summary>
    /// <param name="token">The token of the turn.</param>
    /// <returns>The etcd key of the turn.</returns>
    public byte[] TurnName(KeySegment token) => Keys.ForOwnKey(Key, Tag, token);

    /// <summary>
    /// Records the tally as etcd answered it.
    /// </summary>
    /// <param name="stored">The tally's key, or null when the tally is absent.</param>
    /// <exception cref="CoordinationException">The value isn't one the provider wrote.</exception>
    public void Load(EtcdKeyValue? stored)
    {
        Count = stored is null ? 0 : EtcdStates.Read(stored.Value).Count;
        Revision = stored?.ModRevision ?? 0;
        IsKnown = true;
    }

    /// <summary>
    /// Records a write of the tally that held.
    /// </summary>
    /// <param name="count">The count written.</param>
    /// <param name="revision">The revision of the write, or null when etcd's answer holds none.</param>
    public void Store(long count, long? revision)
    {
        Count = count;
        Revision = revision ?? 0;
        IsKnown = revision is not null;
    }

    /// <summary>
    /// Forgets the count, so the next group reads the tally before it decides.
    /// </summary>
    public void Forget() => IsKnown = false;

    /// <summary>
    /// Measures the most bytes of keys and values that one request carries for the tally.
    /// </summary>
    /// <returns>The bytes of each name and of the longest value.</returns>
    private long MeasureRequestBytes()
    {
        var value = EtcdStates.Write(Key, long.MaxValue);

        return (NamesPerRequest * (long)(TurnsStart.Length + TurnNameBytes)) + value.Length;
    }
}
