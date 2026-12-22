// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Expiry;

/// <summary>
/// A key that a transaction writes with a deadline, as the expiry index records it.
/// </summary>
/// <param name="KeyspacePath">The keyspace's path, as the key encoding returns it.</param>
/// <param name="KeyPath">The key's path, as the key encoding returns it.</param>
/// <param name="Deadline">The deadline as Unix milliseconds.</param>
internal readonly record struct ConsulExpiringKey(
    string KeyspacePath,
    string KeyPath,
    ulong Deadline
);
