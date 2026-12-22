// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Consul.Wire;

/// <summary>
/// The response to the creation of a session.
/// </summary>
internal sealed class ConsulSessionCreateResponse
{
    /// <summary>
    /// Gets the ID of the session created.
    /// </summary>
    [JsonPropertyName("ID")]
    public string? Id { get; init; }
}
