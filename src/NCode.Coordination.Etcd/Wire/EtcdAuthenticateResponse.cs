// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// The response to a request to authenticate a user.
/// </summary>
internal sealed class EtcdAuthenticateResponse
{
    /// <summary>
    /// Gets the response header.
    /// </summary>
    [JsonPropertyName("header")]
    public EtcdResponseHeader? Header { get; init; }

    /// <summary>
    /// Gets the token that authorizes later requests.
    /// </summary>
    [JsonPropertyName("token")]
    public string? Token { get; init; }
}
