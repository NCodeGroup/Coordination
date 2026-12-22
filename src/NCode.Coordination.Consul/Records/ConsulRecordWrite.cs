// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Records;

/// <summary>
/// A write of a record's key: its keyspace, its path, its value and its time to live, when it has one.
/// </summary>
internal sealed class ConsulRecordWrite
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
    /// Gets the time to live, which starts when the write's attempt reads the clock, or null for a record that lasts
    /// until it is deleted.
    /// </summary>
    public TimeToLive? TimeToLive { get; init; }
}
