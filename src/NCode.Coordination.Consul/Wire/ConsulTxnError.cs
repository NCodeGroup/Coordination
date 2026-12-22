// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Consul.Wire;

/// <summary>
/// The failure of one operation of a transaction that rolled back.
/// </summary>
internal sealed class ConsulTxnError
{
    /// <summary>
    /// Gets the position of the failed operation in the transaction.
    /// </summary>
    [JsonPropertyName("OpIndex")]
    public int OpIndex { get; init; }

    /// <summary>
    /// Gets Consul's description of the failure.
    /// </summary>
    [JsonPropertyName("What")]
    public string? What { get; init; }
}
