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
    /// The response header.
    /// </summary>
    [JsonPropertyName("header")]
    public EtcdResponseHeader? Header { get; init; }

    /// <summary>
    /// The members of the cluster, or <see langword="null"/> when there are none.
    /// </summary>
    [JsonPropertyName("members")]
    public EtcdMember[]? Members { get; init; }
}
