// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// A request for the members of the cluster.
/// </summary>
internal sealed class EtcdMemberListRequest
{
    /// <summary>
    /// Gets a value indicating whether the answer must be linearizable, rather than from the answering member's own
    /// view.
    /// </summary>
    [JsonPropertyName("linearizable")]
    public bool Linearizable { get; init; }
}
