// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// The body that etcd's JSON gateway answers a failed request with.
/// </summary>
internal sealed class EtcdErrorResponse
{
    /// <summary>
    /// Gets the gRPC status code of the failure.
    /// </summary>
    [JsonPropertyName("code")]
    public int Code { get; init; }

    /// <summary>
    /// Gets the failure's message.
    /// </summary>
    [JsonPropertyName("message")]
    public string? Message { get; init; }
}
