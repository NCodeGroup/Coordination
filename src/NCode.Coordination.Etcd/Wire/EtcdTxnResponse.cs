// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// The response to a transaction.
/// </summary>
internal sealed class EtcdTxnResponse
{
    /// <summary>
    /// Gets the response header.
    /// </summary>
    [JsonPropertyName("header")]
    public EtcdResponseHeader? Header { get; init; }

    /// <summary>
    /// Gets a value indicating whether every condition held, so the success operations ran.
    /// </summary>
    [JsonPropertyName("succeeded")]
    public bool Succeeded { get; init; }

    // The generated reader sets null for a field the gateway omits, which the init accessor reads as empty.
    /// <summary>
    /// Gets the results of the operations that ran, in order, empty when none did.
    /// </summary>
    [JsonPropertyName("responses")]
    public EtcdResponseOp[] Responses
    {
        get;
        init => field = value ?? [];
    } = [];
}
