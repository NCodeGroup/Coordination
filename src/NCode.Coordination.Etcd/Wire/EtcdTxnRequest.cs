// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// A transaction, which makes its success operations when every condition holds and its failure operations otherwise.
/// </summary>
internal sealed class EtcdTxnRequest
{
    // The generated reader sets null for a field the gateway omits, which the init accessor reads as empty.
    /// <summary>
    /// Gets the conditions, which must all hold for the success operations to run; none by default.
    /// </summary>
    [JsonPropertyName("compare")]
    public EtcdCompare[] Compare
    {
        get;
        init => field = value ?? [];
    } = [];

    // The generated reader sets null for a field the gateway omits, which the init accessor reads as empty.
    /// <summary>
    /// Gets the operations to make when every condition holds; none by default.
    /// </summary>
    [JsonPropertyName("success")]
    public EtcdRequestOp[] Success
    {
        get;
        init => field = value ?? [];
    } = [];

    // The generated reader sets null for a field the gateway omits, which the init accessor reads as empty.
    /// <summary>
    /// Gets the operations to make when a condition does not hold; none by default.
    /// </summary>
    [JsonPropertyName("failure")]
    public EtcdRequestOp[] Failure
    {
        get;
        init => field = value ?? [];
    } = [];
}
