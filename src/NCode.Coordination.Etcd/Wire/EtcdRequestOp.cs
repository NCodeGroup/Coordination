// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// One operation of a transaction, of which exactly one property is set.
/// </summary>
internal sealed class EtcdRequestOp
{
    /// <summary>
    /// Gets the read to make.
    /// </summary>
    [JsonPropertyName("request_range")]
    public EtcdRangeRequest? RequestRange { get; init; }

    /// <summary>
    /// Gets the write to make.
    /// </summary>
    [JsonPropertyName("request_put")]
    public EtcdPutRequest? RequestPut { get; init; }

    /// <summary>
    /// Gets the delete to make.
    /// </summary>
    [JsonPropertyName("request_delete_range")]
    public EtcdDeleteRangeRequest? RequestDeleteRange { get; init; }

    /// <summary>
    /// Gets the nested transaction to make.
    /// </summary>
    [JsonPropertyName("request_txn")]
    public EtcdTxnRequest? RequestTxn { get; init; }
}
