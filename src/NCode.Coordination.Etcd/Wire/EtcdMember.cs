// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// A member of the cluster.
/// </summary>
internal sealed class EtcdMember
{
    /// <summary>
    /// The member's ID.
    /// </summary>
    [JsonPropertyName("ID")]
    public ulong Id { get; init; }

    /// <summary>
    /// The member's name, which is empty until the member has started.
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// Whether the member is a learner, which does not vote.
    /// </summary>
    [JsonPropertyName("isLearner")]
    public bool IsLearner { get; init; }
}
