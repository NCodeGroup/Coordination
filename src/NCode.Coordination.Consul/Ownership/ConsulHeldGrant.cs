// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Ownership;

/// <summary>
/// A grant that a caller holds and renews or releases: the resource, the path of the grant's key, and the grant's
/// fencing token and owner token.
/// </summary>
internal sealed class ConsulHeldGrant
{
    /// <summary>
    /// Gets the key of the resource that the grant holds.
    /// </summary>
    public required CoordinationKey Resource { get; init; }

    /// <summary>
    /// Gets the path of the grant's key.
    /// </summary>
    public required string Path { get; init; }

    /// <summary>
    /// Gets the grant's fencing token, the index at which Consul created its key.
    /// </summary>
    public required FencingToken Token { get; init; }

    /// <summary>
    /// Gets the grant's owner token.
    /// </summary>
    public required OwnerToken Owner { get; init; }
}
