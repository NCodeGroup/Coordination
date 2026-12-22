// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Consul.Values;

/// <summary>
/// One typed segment of a key or of a set's member as a value under a key holds it: exactly one of its fields is set.
/// </summary>
internal sealed class ConsulSegmentValue
{
    /// <summary>
    /// Gets the text of a text segment, and null for any other kind.
    /// </summary>
    [JsonPropertyName("t")]
    public string? Text { get; init; }

    /// <summary>
    /// Gets the number of a number segment, and null for any other kind.
    /// </summary>
    [JsonPropertyName("n")]
    public long? Number { get; init; }

    /// <summary>
    /// Gets the UUID of a UUID segment, and null for any other kind.
    /// </summary>
    [JsonPropertyName("u")]
    public Guid? Uuid { get; init; }
}
