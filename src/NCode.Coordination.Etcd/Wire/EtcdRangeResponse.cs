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
    /// Gets the response header.
    /// </summary>
    [JsonPropertyName("header")]
    public EtcdResponseHeader? Header { get; init; }

    // The generated reader sets null for a field the gateway omits, which the init accessor reads as empty.
    /// <summary>
    /// Gets the keys read, empty when the range holds none.
    /// </summary>
    [JsonPropertyName("kvs")]
    public EtcdKeyValue[] Kvs
    {
        get;
        init => field = value ?? [];
    } = [];

    /// <summary>
    /// Gets a value indicating whether more keys are in the range than the request's limit returned.
    /// </summary>
    [JsonPropertyName("more")]
    public bool More { get; init; }

    /// <summary>
    /// Gets the number of keys in the range.
    /// </summary>
    [JsonPropertyName("count")]
    public long Count { get; init; }
}
