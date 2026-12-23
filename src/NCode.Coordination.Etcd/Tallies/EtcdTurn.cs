// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Tallies;

/// <summary>
/// A turn that has come: while its keys exist, no other group writes the tallies.
/// </summary>
/// <param name="names">The etcd key of the turn under each tally, in the order of the tallies.</param>
/// <param name="revision">The revision that created the keys.</param>
// ADR-1060 rule 6.
internal sealed class EtcdTurn(byte[][] names, long revision)
{
    /// <summary>
    /// Gets the etcd key of the turn under each tally, in the order of the tallies.
    /// </summary>
    public byte[][] Names { get; } = names;

    /// <summary>
    /// Gets the revision that created the keys.
    /// </summary>
    public long Revision { get; } = revision;

    /// <summary>
    /// Gets or sets a value indicating whether a write that held deleted the turn's keys.
    /// </summary>
    public bool IsSpent { get; set; }
}
