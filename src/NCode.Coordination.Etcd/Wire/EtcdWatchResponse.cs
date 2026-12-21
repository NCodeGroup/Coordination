// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// One response of a watch: its creation, its cancellation, a progress notification or a group of changes.
/// </summary>
internal sealed class EtcdWatchResponse
{
    /// <summary>
    /// Gets the response header, whose revision a response with no event reports as the watch's progress.
    /// </summary>
    [JsonPropertyName("header")]
    public EtcdResponseHeader? Header { get; init; }

    /// <summary>
    /// Gets a value indicating whether the response answers the request that created the watch.
    /// </summary>
    [JsonPropertyName("created")]
    public bool Created { get; init; }

    /// <summary>
    /// Gets a value indicating whether etcd ended the watch.
    /// </summary>
    [JsonPropertyName("canceled")]
    public bool Canceled { get; init; }

    /// <summary>
    /// Gets the revision that etcd compacted the history to, above 0 when etcd ended the watch because the revision
    /// it starts from was compacted.
    /// </summary>
    [JsonPropertyName("compact_revision")]
    public long CompactRevision { get; init; }

    /// <summary>
    /// Gets etcd's reason for ending the watch, or null when it gave none.
    /// </summary>
    [JsonPropertyName("cancel_reason")]
    public string? CancelReason { get; init; }

    /// <summary>
    /// Gets the changes, in revision order, empty when the response carries none.
    /// </summary>
    [JsonPropertyName("events")]
    public EtcdWatchEvent[] Events
    {
        get;
        init => field = value ?? [];
    } = [];
}
