// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Consul.Values;

/// <summary>
/// The value that the provider keeps under each key of a primitive: the key it belongs to and the primitive's state,
/// such as a count or a set's member. A key's deadline is its flags, not part of its value.
/// </summary>
// ADR-1041 rules 3 and 6.
internal sealed class ConsulState
{
    /// <summary>
    /// Gets the version of the value's format.
    /// </summary>
    [JsonPropertyName("v")]
    public int Version { get; init; }

    /// <summary>
    /// Gets the typed segments of the key the value belongs to, empty when the value holds none.
    /// </summary>
    [JsonPropertyName("key")]
    public ConsulSegmentValue[] Key
    {
        get;
        init => field = value ?? [];
    } = [];

    /// <summary>
    /// Gets the count that the key holds: a counter's count, a sequence's last number or a set's number of members.
    /// </summary>
    [JsonPropertyName("count")]
    public long Count { get; init; }

    /// <summary>
    /// Gets the member of a set that the key holds, and null for any other key.
    /// </summary>
    [JsonPropertyName("member")]
    public ConsulSegmentValue? Member { get; init; }
}
