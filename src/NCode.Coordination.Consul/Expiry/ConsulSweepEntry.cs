// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Expiry;

/// <summary>
/// What the sweep of one entry of a bucket sends: the operations on the entry's key and on the entry itself, and the
/// set whose count it lowers when the key is a member of a set.
/// </summary>
/// <param name="Operations">The operations, none when the entry needs no sweep yet.</param>
/// <param name="Count">The set's key as the sweep read it, or null when the entry lowers no set's count.</param>
// ADR-1040 rule 9 and ADR-1041 rule 7.
internal sealed record ConsulSweepEntry(
    ImmutableArray<ConsulTxnKv> Operations,
    ConsulSetCount? Count
)
{
    /// <summary>
    /// Gets the sweep of an entry that needs none yet, such as one that waits for its deadline.
    /// </summary>
    public static ConsulSweepEntry None { get; } = new([], null);
}
