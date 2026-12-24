// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// Builds the compares that guard the provider's transactions.
/// </summary>
// ADR-1048 rules 2 and 4, and ADR-1060 rules 5 and 6.
internal static class EtcdCompares
{
    /// <summary>
    /// Builds the compare that holds when a key is absent: its creation revision is 0.
    /// </summary>
    /// <param name="key">The key's bytes.</param>
    /// <returns>The compare.</returns>
    public static EtcdCompare Absent(byte[] key)
    {
        return new EtcdCompare
        {
            Result = EtcdCompare.Results.Equal,
            Target = EtcdCompare.Targets.Create,
            Key = key,
        };
    }

    /// <summary>
    /// Builds the compare that holds when a range has no key: the creation revision of every key of the range is 0.
    /// </summary>
    /// <param name="key">The first key of the range, inclusive.</param>
    /// <param name="rangeEnd">The end of the range, exclusive.</param>
    /// <returns>The compare.</returns>
    public static EtcdCompare NoneIn(byte[] key, byte[] rangeEnd)
    {
        return new EtcdCompare
        {
            Result = EtcdCompare.Results.Equal,
            Target = EtcdCompare.Targets.Create,
            Key = key,
            RangeEnd = rangeEnd,
        };
    }

    /// <summary>
    /// Builds the compare that holds when no key of a range has been created after a revision: every creation revision
    /// of the range is below the next one. A write to a key that is present, which keeps its creation revision, leaves
    /// the compare holding.
    /// </summary>
    /// <param name="key">The first key of the range, inclusive.</param>
    /// <param name="rangeEnd">The end of the range, exclusive.</param>
    /// <param name="revision">The revision of the read.</param>
    /// <returns>The compare.</returns>
    public static EtcdCompare NoneCreatedSince(byte[] key, byte[] rangeEnd, long revision)
    {
        return new EtcdCompare
        {
            Result = EtcdCompare.Results.Less,
            Target = EtcdCompare.Targets.Create,
            Key = key,
            RangeEnd = rangeEnd,
            CreateRevision = revision + 1,
        };
    }

    /// <summary>
    /// Builds the compare that holds while the key that a revision created is present.
    /// </summary>
    /// <param name="key">The key's bytes.</param>
    /// <param name="revision">The creation revision of the key.</param>
    /// <returns>The compare.</returns>
    public static EtcdCompare CreatedAt(byte[] key, long revision)
    {
        return new EtcdCompare
        {
            Result = EtcdCompare.Results.Equal,
            Target = EtcdCompare.Targets.Create,
            Key = key,
            CreateRevision = revision,
        };
    }

    /// <summary>
    /// Builds the compare that holds when a key is present: its version is above 0.
    /// </summary>
    /// <param name="key">The key's bytes.</param>
    /// <returns>The compare.</returns>
    public static EtcdCompare Present(byte[] key)
    {
        return new EtcdCompare
        {
            Result = EtcdCompare.Results.Greater,
            Target = EtcdCompare.Targets.Version,
            Key = key,
        };
    }

    /// <summary>
    /// Builds the compare that holds when a key has not been written since a revision: its modification revision is
    /// that revision.
    /// </summary>
    /// <param name="key">The key's bytes.</param>
    /// <param name="revision">The modification revision the key was read at.</param>
    /// <returns>The compare.</returns>
    public static EtcdCompare Unchanged(byte[] key, long revision)
    {
        return new EtcdCompare
        {
            Result = EtcdCompare.Results.Equal,
            Target = EtcdCompare.Targets.Mod,
            Key = key,
            ModRevision = revision,
        };
    }

    /// <summary>
    /// Builds the compare that holds when no key of a range has been written after a revision: every modification
    /// revision of the range is below the next one.
    /// </summary>
    /// <param name="key">The first key of the range, inclusive.</param>
    /// <param name="rangeEnd">The end of the range, exclusive.</param>
    /// <param name="revision">The revision of the read.</param>
    /// <returns>The compare.</returns>
    public static EtcdCompare UnchangedSince(byte[] key, byte[] rangeEnd, long revision)
    {
        return new EtcdCompare
        {
            Result = EtcdCompare.Results.Less,
            Target = EtcdCompare.Targets.Mod,
            Key = key,
            RangeEnd = rangeEnd,
            ModRevision = revision + 1,
        };
    }
}
