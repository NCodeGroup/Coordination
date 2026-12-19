// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// A request to write a key.
/// </summary>
internal sealed class EtcdPutRequest
{
    /// <summary>
    /// The key to write.
    /// </summary>
    [JsonPropertyName("key")]
    public byte[]? Key { get; init; }

    /// <summary>
    /// The value to write.
    /// </summary>
    [JsonPropertyName("value")]
    public byte[]? Value { get; init; }

    /// <summary>
    /// The ID of the lease to attach the key to, or 0 for none.
    /// </summary>
    [JsonPropertyName("lease")]
    public long Lease { get; init; }

    /// <summary>
    /// Whether to return the key's previous value.
    /// </summary>
    [JsonPropertyName("prev_kv")]
    public bool PrevKv { get; init; }

    /// <summary>
    /// Whether to keep the lease the key is already attached to.
    /// </summary>
    [JsonPropertyName("ignore_lease")]
    public bool IgnoreLease { get; init; }
}
