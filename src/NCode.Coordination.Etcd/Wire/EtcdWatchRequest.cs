// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// The body of a watch request, which the JSON gateway reads as the stream's one message.
/// </summary>
internal sealed class EtcdWatchRequest
{
    /// <summary>
    /// Gets the request that creates the watch.
    /// </summary>
    [JsonPropertyName("create_request")]
    public EtcdWatchCreateRequest? CreateRequest { get; init; }
}
