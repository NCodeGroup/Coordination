// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Expiry;

/// <summary>
/// A write of a key whose time to live starts at the write: its keyspace, its path, its value and its time to live.
/// </summary>
internal sealed class ConsulExpiringWrite
{
    /// <summary>
    /// Gets the keyspace's path, as the key encoding returns it.
    /// </summary>
    public required string KeyspacePath { get; init; }

    /// <summary>
    /// Gets the key's path, as the key encoding returns it.
    /// </summary>
    public required string Path { get; init; }

    /// <summary>
    /// Gets the value that the key holds.
    /// </summary>
    public required byte[] Value { get; init; }

    /// <summary>
    /// Gets the time to live, which starts when the write's attempt reads the clock.
    /// </summary>
    public required TimeToLive TimeToLive { get; init; }

    /// <summary>
    /// Returns the key that a write at an instant records in the expiry index.
    /// </summary>
    /// <param name="deadline">The deadline of the write, as Unix milliseconds.</param>
    /// <returns>The key, its keyspace and its deadline.</returns>
    public ConsulExpiringKey At(ulong deadline) => new(KeyspacePath, Path, deadline);
}
