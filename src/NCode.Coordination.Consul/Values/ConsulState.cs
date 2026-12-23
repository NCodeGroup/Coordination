// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Consul.Values;

/// <summary>
/// The value that the provider keeps under each key of a primitive: the key it belongs to and the primitive's state,
/// such as a count, a set's member, a record's value, a grant's owner, a leader's value, a topic's recent messages or a
/// group member's node. A key's deadline is its flags, not part of its value.
/// </summary>
// ADR-1041 rules 3 and 6, and ADR-1043 rule 1.
internal sealed class ConsulState
{
    /// <summary>
    /// Gets the version of the value's format.
    /// </summary>
    [JsonPropertyName("v")]
    public int Version { get; init; }

    /// <summary>
    /// Gets the typed segments of the key the value belongs to, which every value holds.
    /// </summary>
    [JsonPropertyName("key")]
    public required ConsulSegmentValue[] Key { get; init; }

    /// <summary>
    /// Gets the count that the key holds, which every value holds: a counter's count, a sequence's last number or a
    /// set's number of members, and 0 for any other key.
    /// </summary>
    [JsonPropertyName("count")]
    public required long Count { get; init; }

    /// <summary>
    /// Gets the member of a set that the key holds, and null for any other key.
    /// </summary>
    [JsonPropertyName("member")]
    public ConsulSegmentValue? Member { get; init; }

    /// <summary>
    /// Gets the partition depth of a record's key, and null for a depth of 0 and for any other key.
    /// </summary>
    [JsonPropertyName("depth")]
    public int? Depth { get; init; }

    /// <summary>
    /// Gets the value of a record that the key holds, and null for any other key.
    /// </summary>
    [JsonPropertyName("record")]
    public byte[]? Record { get; init; }

    /// <summary>
    /// Gets the owner token of a grant that the key holds, such as a lease's or a semaphore slot's, and null for any
    /// other key.
    /// </summary>
    [JsonPropertyName("owner")]
    public string? Owner { get; init; }

    /// <summary>
    /// Gets the value that a leader publishes, which a leader's key holds when the value isn't empty, and null for any
    /// other key.
    /// </summary>
    [JsonPropertyName("data")]
    public byte[]? Data { get; init; }

    /// <summary>
    /// Gets the payloads of the most recent messages of a topic, oldest first, the last numbered by the topic's count,
    /// and null for any other key.
    /// </summary>
    [JsonPropertyName("messages")]
    public byte[][]? Messages { get; init; }

    /// <summary>
    /// Gets the node id of a group's member that the key holds, and null for any other key.
    /// </summary>
    [JsonPropertyName("node")]
    public string? Node { get; init; }

    /// <summary>
    /// Gets the address of a group's member that the key holds, and null for any other key.
    /// </summary>
    [JsonPropertyName("address")]
    public string? Address { get; init; }

    /// <summary>
    /// Gets the metadata of a group's member that the key holds, and null for a member without metadata and for any
    /// other key.
    /// </summary>
    [JsonPropertyName("metadata")]
    public Dictionary<string, string>? Metadata { get; init; }
}
