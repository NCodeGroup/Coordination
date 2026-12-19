// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// The response to a read of a key or a range of keys.
/// </summary>
internal sealed class EtcdRangeResponse
{
    /// <summary>
    /// The response header.
    /// </summary>
    [JsonPropertyName("header")]
    public EtcdResponseHeader? Header { get; init; }

    /// <summary>
    /// The keys read, or <see langword="null"/> when there are none.
    /// </summary>
    [JsonPropertyName("kvs")]
    public EtcdKeyValue[]? Kvs { get; init; }

    /// <summary>
    /// Whether more keys are in the range than the request's limit returned.
    /// </summary>
    [JsonPropertyName("more")]
    public bool More { get; init; }

    /// <summary>
    /// The number of keys in the range.
    /// </summary>
    [JsonPropertyName("count")]
    public long Count { get; init; }
}
