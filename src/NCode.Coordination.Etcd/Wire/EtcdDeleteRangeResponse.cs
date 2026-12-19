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
    /// The response header.
    /// </summary>
    [JsonPropertyName("header")]
    public EtcdResponseHeader? Header { get; init; }

    /// <summary>
    /// The number of keys deleted.
    /// </summary>
    [JsonPropertyName("deleted")]
    public long Deleted { get; init; }

    /// <summary>
    /// The keys deleted, when the request asked for them.
    /// </summary>
    [JsonPropertyName("prev_kvs")]
    public EtcdKeyValue[]? PrevKvs { get; init; }
}
