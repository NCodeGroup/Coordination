// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// A request to authenticate a user.
/// </summary>
internal sealed class EtcdAuthenticateRequest
{
    /// <summary>
    /// Gets the user's name.
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>
    /// Gets the user's password.
    /// </summary>
    [JsonPropertyName("password")]
    public string? Password { get; init; }
}
