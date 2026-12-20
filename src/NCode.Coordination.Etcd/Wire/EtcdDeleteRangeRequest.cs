// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// A request to delete a key or a range of keys.
/// </summary>
internal sealed class EtcdDeleteRangeRequest
{
    /// <summary>
    /// Gets the first key of the range, or the one key to delete.
    /// </summary>
    [JsonPropertyName("key")]
    public byte[]? Key { get; init; }

    /// <summary>
    /// Gets the end of the range, exclusive.
    /// </summary>
    [JsonPropertyName("range_end")]
    public byte[]? RangeEnd { get; init; }

    /// <summary>
    /// Gets a value indicating whether to return the deleted keys.
    /// </summary>
    [JsonPropertyName("prev_kv")]
    public bool PrevKv { get; init; }
}
