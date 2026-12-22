// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Consul.Wire;

/// <summary>
/// The response to a transaction.
/// </summary>
internal sealed class ConsulTxnResponse
{
    /// <summary>
    /// Gets the results of a committed transaction's operations, empty when Consul writes none.
    /// </summary>
    [JsonPropertyName("Results")]
    public ConsulTxnResult[] Results
    {
        get;
        init => field = value ?? [];
    } = [];

    /// <summary>
    /// Gets the failures of a rolled-back transaction's operations, empty when Consul writes none.
    /// </summary>
    [JsonPropertyName("Errors")]
    public ConsulTxnError[] Errors
    {
        get;
        init => field = value ?? [];
    } = [];
}
