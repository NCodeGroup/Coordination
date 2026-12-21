// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// A request to read a key or a range of keys.
/// </summary>
internal sealed class EtcdRangeRequest
{
    /// <summary>
    /// Gets the first key of the range, or the one key to read.
    /// </summary>
    [JsonPropertyName("key")]
    public byte[]? Key { get; init; }

    /// <summary>
    /// Gets the end of the range, exclusive.
    /// </summary>
    [JsonPropertyName("range_end")]
    public byte[]? RangeEnd { get; init; }

    /// <summary>
    /// Gets the most keys to return, or 0 for no limit.
    /// </summary>
    [JsonPropertyName("limit")]
    public long Limit { get; init; }

    /// <summary>
    /// Gets the revision to read at, or 0 for the latest.
    /// </summary>
    [JsonPropertyName("revision")]
    public long Revision { get; init; }

    /// <summary>
    /// Gets a value indicating whether to return only the count of the keys.
    /// </summary>
    [JsonPropertyName("count_only")]
    public bool CountOnly { get; init; }

    /// <summary>
    /// Gets the least modification revision of the keys to return or count, or 0 for no bound.
    /// </summary>
    [JsonPropertyName("min_mod_revision")]
    public long MinModRevision { get; init; }
}
