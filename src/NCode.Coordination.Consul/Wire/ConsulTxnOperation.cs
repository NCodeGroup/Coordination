// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Consul.Wire;

/// <summary>
/// One operation in the body of a transaction.
/// </summary>
internal sealed class ConsulTxnOperation
{
    /// <summary>
    /// Gets the operation on the key-value store.
    /// </summary>
    [JsonPropertyName("KV")]
    public ConsulTxnKv? Kv { get; init; }
}
