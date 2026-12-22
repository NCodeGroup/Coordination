// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Ownership;

/// <summary>
/// One attempt to create a grant's key: the key's path, the instant that the attempt read, the key as the attempt read
/// it, and the checks and the writes of other keys that the transaction holds besides the grant's.
/// </summary>
internal sealed class ConsulGrantAttempt
{
    /// <summary>
    /// Gets the path of the grant's key.
    /// </summary>
    public required string Path { get; init; }

    /// <summary>
    /// Gets the instant that the attempt read, as Unix milliseconds.
    /// </summary>
    public required long Now { get; init; }

    /// <summary>
    /// Gets the grant's key as the attempt read it, past its deadline, which the transaction replaces by its index; or
    /// null when the key was absent.
    /// </summary>
    public ConsulKvEntry? Stored { get; init; }

    /// <summary>
    /// Gets the checks of other keys, which follow the session's check and come before the grant key's own.
    /// </summary>
    public ImmutableArray<ConsulTxnKv> Checks { get; init; } = [];

    /// <summary>
    /// Gets the writes of other keys, which come before the grant key's own.
    /// </summary>
    public ImmutableArray<ConsulTxnKv> Writes { get; init; } = [];
}
