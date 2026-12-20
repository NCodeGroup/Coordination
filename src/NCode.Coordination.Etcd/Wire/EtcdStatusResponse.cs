// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// The response to a request for a member's status.
/// </summary>
internal sealed class EtcdStatusResponse
{
    /// <summary>
    /// Gets the response header.
    /// </summary>
    [JsonPropertyName("header")]
    public EtcdResponseHeader? Header { get; init; }

    /// <summary>
    /// Gets the version of etcd that the member runs.
    /// </summary>
    [JsonPropertyName("version")]
    public string? Version { get; init; }

    /// <summary>
    /// Gets the ID of the member that the answering member believes leads the cluster, which is 0 without a leader.
    /// </summary>
    [JsonPropertyName("leader")]
    public ulong Leader { get; init; }

    // The generated reader sets null for a field the gateway omits, which the init accessor reads as empty.
    /// <summary>
    /// Gets the errors that the member reports, empty when there are none.
    /// </summary>
    [JsonPropertyName("errors")]
    public string[] Errors
    {
        get;
        init => field = value ?? [];
    } = [];

    /// <summary>
    /// Gets a value indicating whether the member is a learner, which does not vote.
    /// </summary>
    [JsonPropertyName("isLearner")]
    public bool IsLearner { get; init; }
}
