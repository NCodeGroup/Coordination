// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Ownership;

/// <summary>
/// A grant that an operation makes, such as a lease's, a semaphore slot's or a leader's: the resource, the grant's
/// terms and owner token, the value its holder publishes and the path of its keyspace. A session that the terms bind
/// it to is one that the provider issued in the resource's keyspace, so the session's id is its ID in Consul.
/// </summary>
internal sealed record ConsulGrantWrite
{
    /// <summary>
    /// Gets the key of the resource that the grant holds.
    /// </summary>
    public required CoordinationKey Resource { get; init; }

    /// <summary>
    /// Gets how long the grant lasts.
    /// </summary>
    public required LeaseTerms Terms { get; init; }

    /// <summary>
    /// Gets the grant's owner token.
    /// </summary>
    public required OwnerToken Owner { get; init; }

    /// <summary>
    /// Gets the value that the grant's holder publishes, such as a leader's, which the grant's key holds; empty for a
    /// grant that publishes none.
    /// </summary>
    public ReadOnlyMemory<byte> Data { get; init; }

    /// <summary>
    /// Gets the path of the resource's keyspace, as the key encoding returns it.
    /// </summary>
    public required string KeyspacePath { get; init; }
}
