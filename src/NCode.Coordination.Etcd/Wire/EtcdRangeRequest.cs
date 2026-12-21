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
    /// The names of the orders that etcd sorts the keys of a read in.
    /// </summary>
    public static class SortOrders
    {
        /// <summary>
        /// The greatest value first.
        /// </summary>
        public const string Descend = "DESCEND";
    }

    /// <summary>
    /// The names of the fields that etcd sorts the keys of a read by.
    /// </summary>
    public static class SortTargets
    {
        /// <summary>
        /// The key's modify revision.
        /// </summary>
        public const string Mod = "MOD";
    }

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
    /// Gets the least modification revision of the keys to return, or 0 for no bound.
    /// </summary>
    /// <remarks>
    /// etcd applies the bound to the keys it returns, never to the count, which holds every key of the range.
    /// </remarks>
    [JsonPropertyName("min_mod_revision")]
    public long MinModRevision { get; init; }

    /// <summary>
    /// Gets a value indicating whether to return the keys without their values.
    /// </summary>
    [JsonPropertyName("keys_only")]
    public bool KeysOnly { get; init; }

    /// <summary>
    /// Gets the order to sort the keys in, one of <see cref="SortOrders"/>, or null for etcd's order of the keys.
    /// </summary>
    [JsonPropertyName("sort_order")]
    public string? SortOrder { get; init; }

    /// <summary>
    /// Gets the field to sort the keys by, one of <see cref="SortTargets"/>, or null for the key.
    /// </summary>
    [JsonPropertyName("sort_target")]
    public string? SortTarget { get; init; }
}
