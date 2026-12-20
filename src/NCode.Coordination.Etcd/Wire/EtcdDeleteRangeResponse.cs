// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// The response to a delete of a key or a range of keys.
/// </summary>
internal sealed class EtcdDeleteRangeResponse
{
    /// <summary>
    /// Gets the response header.
    /// </summary>
    [JsonPropertyName("header")]
    public EtcdResponseHeader? Header { get; init; }

    /// <summary>
    /// Gets the number of keys deleted.
    /// </summary>
    [JsonPropertyName("deleted")]
    public long Deleted { get; init; }

    // The generated reader sets null for a field the gateway omits, which the init accessor reads as empty.
    /// <summary>
    /// Gets the keys deleted when the request asked for them, and none otherwise.
    /// </summary>
    [JsonPropertyName("prev_kvs")]
    public EtcdKeyValue[] PrevKvs
    {
        get;
        init => field = value ?? [];
    } = [];
}
