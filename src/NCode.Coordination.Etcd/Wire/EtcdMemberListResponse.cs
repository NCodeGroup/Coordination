// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// The response to a request for the members of the cluster.
/// </summary>
internal sealed class EtcdMemberListResponse
{
    /// <summary>
    /// Gets the response header.
    /// </summary>
    [JsonPropertyName("header")]
    public EtcdResponseHeader? Header { get; init; }

    // The generated reader sets null for a field the gateway omits, which the init accessor reads as empty.
    /// <summary>
    /// Gets the members of the cluster, empty when the answer lists none.
    /// </summary>
    [JsonPropertyName("members")]
    public EtcdMember[] Members
    {
        get;
        init => field = value ?? [];
    } = [];
}
