// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Values;

/// <summary>
/// The value that the provider keeps under each key of a primitive: the key it belongs to, its partition depth, and
/// the primitive's count or, for a set, the member.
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
    /// Gets the partition depth of the key the value belongs to.
    /// </summary>
    [JsonPropertyName("depth")]
    public int Depth { get; init; }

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
}
