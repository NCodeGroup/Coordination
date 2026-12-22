// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Consul.Wire;

/// <summary>
/// The result of one operation of a committed transaction.
/// </summary>
internal sealed class ConsulTxnResult
{
    /// <summary>
    /// Gets the entry the operation read or wrote.
    /// </summary>
    [JsonPropertyName("KV")]
    public ConsulKvEntry? Kv { get; init; }
}
