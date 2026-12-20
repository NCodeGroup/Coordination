// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// The response to a write of a key.
/// </summary>
internal sealed class EtcdPutResponse
{
    /// <summary>
    /// Gets the response header.
    /// </summary>
    [JsonPropertyName("header")]
    public EtcdResponseHeader? Header { get; init; }

    /// <summary>
    /// Gets the key's previous value, when the request asked for it and the key existed.
    /// </summary>
    [JsonPropertyName("prev_kv")]
    public EtcdKeyValue? PrevKv { get; init; }
}
