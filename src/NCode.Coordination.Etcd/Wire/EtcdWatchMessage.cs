// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// One line of a watch's answer, which the JSON gateway writes as a result or as an error that ends the stream.
/// </summary>
internal sealed class EtcdWatchMessage
{
    /// <summary>
    /// Gets the response of the watch, or null when the line is an error.
    /// </summary>
    [JsonPropertyName("result")]
    public EtcdWatchResponse? Result { get; init; }

    /// <summary>
    /// Gets the error that ended the stream, or null when the line is a result.
    /// </summary>
    [JsonPropertyName("error")]
    public JsonElement? Error { get; init; }
}
