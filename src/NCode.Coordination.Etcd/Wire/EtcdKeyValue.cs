// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// A key, its value and its revisions, as etcd stores them.
/// </summary>
internal sealed class EtcdKeyValue
{
    /// <summary>
    /// Gets the key's bytes.
    /// </summary>
    [JsonPropertyName("key")]
    public byte[]? Key { get; init; }

    /// <summary>
    /// Gets the value's bytes.
    /// </summary>
    [JsonPropertyName("value")]
    public byte[]? Value { get; init; }

    /// <summary>
    /// Gets the revision at which the key was created.
    /// </summary>
    [JsonPropertyName("create_revision")]
    public long CreateRevision { get; init; }

    /// <summary>
    /// Gets the revision at which the key was last modified.
    /// </summary>
    [JsonPropertyName("mod_revision")]
    public long ModRevision { get; init; }

    /// <summary>
    /// Gets the number of modifications since the key was created.
    /// </summary>
    [JsonPropertyName("version")]
    public long Version { get; init; }

    /// <summary>
    /// Gets the ID of the lease the key is attached to, or 0 when it has none.
    /// </summary>
    [JsonPropertyName("lease")]
    public long Lease { get; init; }
}
