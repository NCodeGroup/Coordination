// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// One change that a watch reports: a key written or deleted.
/// </summary>
internal sealed class EtcdWatchEvent
{
    /// <summary>
    /// The type that etcd gives a deletion.
    /// </summary>
    public const string DeleteType = "DELETE";

    /// <summary>
    /// Gets the type of the change: <c>DELETE</c> for a deletion, or null for a write, which etcd leaves out as its
    /// default.
    /// </summary>
    [JsonPropertyName("type")]
    public string? Type { get; init; }

    /// <summary>
    /// Gets the key as the change left it: its value and revisions after a write, and its name and the revision of
    /// the deletion after a deletion.
    /// </summary>
    [JsonPropertyName("kv")]
    public EtcdKeyValue? Kv { get; init; }

    /// <summary>
    /// Gets the key as it was before the change, when the watch asked for it and etcd still holds it.
    /// </summary>
    [JsonPropertyName("prev_kv")]
    public EtcdKeyValue? PrevKv { get; init; }

    /// <summary>
    /// Gets a value indicating whether the change is a deletion.
    /// </summary>
    [JsonIgnore]
    public bool IsDelete => string.Equals(Type, DeleteType, StringComparison.Ordinal);
}
