// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// The result of one operation of a transaction, of which exactly one property is set.
/// </summary>
internal sealed class EtcdResponseOp
{
    /// <summary>
    /// Gets the result of a read.
    /// </summary>
    [JsonPropertyName("response_range")]
    public EtcdRangeResponse? ResponseRange { get; init; }

    /// <summary>
    /// Gets the result of a write.
    /// </summary>
    [JsonPropertyName("response_put")]
    public EtcdPutResponse? ResponsePut { get; init; }

    /// <summary>
    /// Gets the result of a delete.
    /// </summary>
    [JsonPropertyName("response_delete_range")]
    public EtcdDeleteRangeResponse? ResponseDeleteRange { get; init; }

    /// <summary>
    /// Gets the result of a nested transaction.
    /// </summary>
    [JsonPropertyName("response_txn")]
    public EtcdTxnResponse? ResponseTxn { get; init; }
}
