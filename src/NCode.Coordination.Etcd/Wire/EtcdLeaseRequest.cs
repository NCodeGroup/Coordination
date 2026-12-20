// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// A request to grant, revoke or keep alive a lease.
/// </summary>
internal sealed class EtcdLeaseRequest
{
    /// <summary>
    /// Gets the lease's ID, which a grant leaves 0 for etcd to choose.
    /// </summary>
    [JsonPropertyName("ID")]
    public long Id { get; init; }

    /// <summary>
    /// Gets the lease's time to live in seconds, which only a grant sets.
    /// </summary>
    [JsonPropertyName("TTL")]
    public long Ttl { get; init; }
}
