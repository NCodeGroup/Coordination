// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// The header that etcd puts on every response.
/// </summary>
internal sealed class EtcdResponseHeader
{
    /// <summary>
    /// Gets the store's revision when etcd handled the request.
    /// </summary>
    [JsonPropertyName("revision")]
    public long Revision { get; init; }

    /// <summary>
    /// Gets the ID of the member that handled the request.
    /// </summary>
    [JsonPropertyName("member_id")]
    public ulong MemberId { get; init; }

    /// <summary>
    /// Gets the raft term when etcd handled the request.
    /// </summary>
    [JsonPropertyName("raft_term")]
    public ulong RaftTerm { get; init; }
}
