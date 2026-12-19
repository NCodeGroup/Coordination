// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// The response to a request to grant or revoke a lease.
/// </summary>
internal sealed class EtcdLeaseResponse
{
    /// <summary>
    /// The response header.
    /// </summary>
    [JsonPropertyName("header")]
    public EtcdResponseHeader? Header { get; init; }

    /// <summary>
    /// The lease's ID.
    /// </summary>
    [JsonPropertyName("ID")]
    public long Id { get; init; }

    /// <summary>
    /// The lease's time to live in seconds, as etcd holds it now.
    /// </summary>
    [JsonPropertyName("TTL")]
    public long Ttl { get; init; }

    /// <summary>
    /// The time to live in seconds that etcd granted, which may exceed the one requested.
    /// </summary>
    [JsonPropertyName("grantedTTL")]
    public long GrantedTtl { get; init; }
}
