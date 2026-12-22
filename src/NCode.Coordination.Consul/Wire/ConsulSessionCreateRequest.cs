// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Consul.Wire;

/// <summary>
/// The request to create a session.
/// </summary>
internal sealed class ConsulSessionCreateRequest
{
    /// <summary>
    /// The behavior that deletes the keys a session holds when the session ends.
    /// </summary>
    public const string DeleteBehavior = "delete";

    /// <summary>
    /// The lock delay that leaves a released key free to lock at once.
    /// </summary>
    public const string NoLockDelay = "0s";

    /// <summary>
    /// Gets the session's name.
    /// </summary>
    [JsonPropertyName("Name")]
    public string? Name { get; init; }

    /// <summary>
    /// Gets the duration, as Consul writes it, for which a released key's lock stays unavailable.
    /// </summary>
    [JsonPropertyName("LockDelay")]
    public string? LockDelay { get; init; }

    /// <summary>
    /// Gets what Consul does with the keys the session holds when it ends, <c>release</c> or <c>delete</c>.
    /// </summary>
    [JsonPropertyName("Behavior")]
    public string? Behavior { get; init; }

    /// <summary>
    /// Gets the duration, as Consul writes it, after which the session ends unless it is renewed.
    /// </summary>
    [JsonPropertyName("TTL")]
    public string? Ttl { get; init; }

    /// <summary>
    /// Gets the health checks the session depends on, or <see langword="null"/> for Consul's default.
    /// </summary>
    [JsonPropertyName("NodeChecks")]
    public string[]? NodeChecks { get; init; }
}
