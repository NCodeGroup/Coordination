// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// A request to create a watch of a key or a range of keys.
/// </summary>
internal sealed class EtcdWatchCreateRequest
{
    /// <summary>
    /// Gets the first key of the range, or the one key to watch.
    /// </summary>
    [JsonPropertyName("key")]
    public byte[]? Key { get; init; }

    /// <summary>
    /// Gets the end of the range, exclusive, or null to watch one key.
    /// </summary>
    [JsonPropertyName("range_end")]
    public byte[]? RangeEnd { get; init; }

    /// <summary>
    /// Gets the revision to watch from, inclusive.
    /// </summary>
    [JsonPropertyName("start_revision")]
    public long StartRevision { get; init; }

    /// <summary>
    /// Gets a value indicating whether etcd sends a response with no event when the watch is idle, whose revision
    /// tells that every change up to it was sent.
    /// </summary>
    [JsonPropertyName("progress_notify")]
    public bool ProgressNotify { get; init; }

    /// <summary>
    /// Gets a value indicating whether each event carries the key's value before the change.
    /// </summary>
    [JsonPropertyName("prev_kv")]
    public bool PrevKv { get; init; }
}
