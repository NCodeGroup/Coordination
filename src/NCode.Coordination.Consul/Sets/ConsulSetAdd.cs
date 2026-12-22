// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Expiry;

namespace NCode.Coordination.Consul.Sets;

/// <summary>
/// An add of a member to a set: the set's key and the paths of its count and its members, and the write of the
/// member's key.
/// </summary>
internal sealed class ConsulSetAdd
{
    /// <summary>
    /// Gets the key of the set.
    /// </summary>
    public required CoordinationKey Key { get; init; }

    /// <summary>
    /// Gets the path of the set's key, which holds its number of members.
    /// </summary>
    public required string CountPath { get; init; }

    /// <summary>
    /// Gets the start of the paths of the set's members.
    /// </summary>
    public required string MembersPath { get; init; }

    /// <summary>
    /// Gets the write of the member's key.
    /// </summary>
    public required ConsulExpiringWrite Member { get; init; }
}
