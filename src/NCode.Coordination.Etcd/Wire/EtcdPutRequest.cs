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
    /// Gets the key to write.
    /// </summary>
    [JsonPropertyName("key")]
    public byte[]? Key { get; init; }

    /// <summary>
    /// Gets the value to write.
    /// </summary>
    [JsonPropertyName("value")]
    public byte[]? Value { get; init; }

    /// <summary>
    /// Gets the ID of the lease to attach the key to, or 0 for none.
    /// </summary>
    [JsonPropertyName("lease")]
    public long Lease { get; init; }

    /// <summary>
    /// Gets a value indicating whether to return the key's previous value.
    /// </summary>
    [JsonPropertyName("prev_kv")]
    public bool PrevKv { get; init; }

    /// <summary>
    /// Gets a value indicating whether to keep the lease that the key has, so the write leaves its expiry as it is.
    /// </summary>
    [JsonPropertyName("ignore_lease")]
    public bool IgnoreLease { get; init; }
}
