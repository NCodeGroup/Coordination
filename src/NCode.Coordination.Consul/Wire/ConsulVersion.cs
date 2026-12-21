// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Consul.Wire;

/// <summary>
/// The version Consul reports for itself.
/// </summary>
internal sealed class ConsulVersion
{
    /// <summary>
    /// Gets the release's version, as Consul writes it.
    /// </summary>
    [JsonPropertyName("HumanVersion")]
    public string? HumanVersion { get; init; }
}
