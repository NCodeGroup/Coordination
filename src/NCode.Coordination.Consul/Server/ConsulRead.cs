// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Server;

/// <summary>
/// How a read of the key-value store asks Consul to answer.
/// </summary>
// ADR-1039 rules 3 and 5.
internal readonly record struct ConsulRead
{
    /// <summary>
    /// Gets a value indicating whether the read returns every key that starts with the path.
    /// </summary>
    public bool Recurse { get; init; }

    /// <summary>
    /// Gets a value indicating whether the read asks for a consistent answer, which the leader confirms.
    /// </summary>
    public bool Consistent { get; init; }

    /// <summary>
    /// Gets the index the read waits to pass, which makes it a blocking query, or null for a read that answers at once.
    /// </summary>
    public ulong? WaitIndex { get; init; }
}
