// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Values;

/// <summary>
/// The value that the provider keeps under each key of a primitive: the key it belongs to and the primitive's count,
/// a set's member, a grant's owner token, a semaphore slot's index and capacity, a leader's value or a group's member.
/// </summary>
// ADR-1049 rule 3.
internal sealed class EtcdState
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
    public EtcdSegmentValue[] Key
    {
        get;
        init => field = value ?? [];
    } = [];

    /// <summary>
    /// Gets the count that the key holds.
    /// </summary>
    [JsonPropertyName("count")]
    public long Count { get; init; }

    /// <summary>
    /// Gets the member of a set that the key holds, and null for any other primitive.
    /// </summary>
    [JsonPropertyName("member")]
    public EtcdSegmentValue? Member { get; init; }

    /// <summary>
    /// Gets the owner token of the grant that the key holds, and null for a key that holds no grant.
    /// </summary>
    [JsonPropertyName("owner")]
    public string? Owner { get; init; }

    /// <summary>
    /// Gets the index of the semaphore slot that the key holds, and null for any other key.
    /// </summary>
    [JsonPropertyName("slot")]
    public int? Slot { get; init; }

    /// <summary>
    /// Gets the capacity of the semaphore whose slot the key holds, and null for any other key.
    /// </summary>
    [JsonPropertyName("capacity")]
    public int? Capacity { get; init; }

    /// <summary>
    /// Gets the value of the leader whose leadership the key holds, and null for any other key.
    /// </summary>
    [JsonPropertyName("data")]
    public byte[]? Data { get; init; }

    /// <summary>
    /// Gets the node id of the group's member that the key holds, and null for any other key.
    /// </summary>
    [JsonPropertyName("node")]
    public string? Node { get; init; }

    /// <summary>
    /// Gets the address of the group's member that the key holds, and null for any other key.
    /// </summary>
    [JsonPropertyName("address")]
    public string? Address { get; init; }

    /// <summary>
    /// Gets the metadata of the group's member that the key holds, and null when it has none or the key holds no
    /// member.
    /// </summary>
    [JsonPropertyName("metadata")]
    public Dictionary<string, string>? Metadata { get; init; }
}
