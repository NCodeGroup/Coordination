// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Server;

/// <summary>
/// The answer to a read of the key-value store.
/// </summary>
/// <param name="Entries">The entries the read found, which are none when the key does not exist.</param>
/// <param name="Index">The index Consul reported for the read, or 0 when it reported none.</param>
// ADR-1039 rules 3 and 5.
internal sealed record ConsulKvRead(ImmutableArray<ConsulKvEntry> Entries, ulong Index)
{
    /// <summary>
    /// Gets the first entry the read found, which is the key itself for a read of one key, or null when it found none.
    /// </summary>
    public ConsulKvEntry? First => Entries.IsEmpty ? null : Entries[0];
}
