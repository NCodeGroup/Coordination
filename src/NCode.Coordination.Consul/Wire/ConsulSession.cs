// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Consul.Wire;

/// <summary>
/// A session, as Consul describes it.
/// </summary>
internal sealed class ConsulSession
{
    /// <summary>
    /// Gets the session's ID.
    /// </summary>
    [JsonPropertyName("ID")]
    public string? Id { get; init; }

    /// <summary>
    /// Gets the session's name.
    /// </summary>
    [JsonPropertyName("Name")]
    public string? Name { get; init; }

    /// <summary>
    /// Gets the node the session was created on.
    /// </summary>
    [JsonPropertyName("Node")]
    public string? Node { get; init; }

    /// <summary>
    /// Gets what Consul does with the keys the session holds when it ends.
    /// </summary>
    [JsonPropertyName("Behavior")]
    public string? Behavior { get; init; }

    /// <summary>
    /// Gets the duration, as Consul writes it, after which the session ends unless it is renewed.
    /// </summary>
    [JsonPropertyName("TTL")]
    public string? Ttl { get; init; }

    /// <summary>
    /// Gets the index at which the session was created.
    /// </summary>
    [JsonPropertyName("CreateIndex")]
    public ulong CreateIndex { get; init; }

    /// <summary>
    /// Gets the index at which the session was last modified.
    /// </summary>
    [JsonPropertyName("ModifyIndex")]
    public ulong ModifyIndex { get; init; }
}
