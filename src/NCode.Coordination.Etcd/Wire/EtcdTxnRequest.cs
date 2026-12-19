// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// A transaction, which makes its success operations when every condition holds and its failure operations otherwise.
/// </summary>
internal sealed class EtcdTxnRequest
{
    /// <summary>
    /// The conditions, which must all hold for the success operations to run.
    /// </summary>
    [JsonPropertyName("compare")]
    public EtcdCompare[]? Compare { get; init; }

    /// <summary>
    /// The operations to make when every condition holds.
    /// </summary>
    [JsonPropertyName("success")]
    public EtcdRequestOp[]? Success { get; init; }

    /// <summary>
    /// The operations to make when a condition does not hold.
    /// </summary>
    [JsonPropertyName("failure")]
    public EtcdRequestOp[]? Failure { get; init; }
}
