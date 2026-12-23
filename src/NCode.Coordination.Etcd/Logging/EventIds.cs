// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Logging;

/// <summary>
/// Names the event ids of the etcd provider's log messages, which are append-only.
/// </summary>
// ADR-1035 rule 2, ADR-1047 rule 11 and ADR-1061 rule 2.
internal static class EventIds
{
    /// <summary>
    /// The first id of the etcd provider's band, which spans 5000 to 5999.
    /// </summary>
    public const int Base = 5000;

    /// <summary>
    /// A watch's stream failed, or could not be opened, and the watch opens it again.
    /// </summary>
    public const int WatchStreamFailed = Base + 1;

    /// <summary>
    /// A watch's periodic check could not read etcd, and the watch moves its stream to the next endpoint.
    /// </summary>
    public const int WatchCheckFailed = Base + 2;

    /// <summary>
    /// A watch's stream delivered no change up to a revision that the last check found, and the watch moves it to the
    /// next endpoint.
    /// </summary>
    public const int WatchStreamStalled = Base + 3;

    /// <summary>
    /// A watch's stream carried a response longer than the limit, so the watch reads its keys again and resyncs.
    /// </summary>
    public const int WatchResponseTooLong = Base + 4;

    /// <summary>
    /// A watch's stream carried a change without its key, so the watch reads its keys again and resyncs.
    /// </summary>
    public const int WatchEventUnreadable = Base + 5;

    /// <summary>
    /// The lease of a session that failed to open could not be revoked, and etcd ends it when its time to live passes.
    /// </summary>
    public const int SessionLeaseRevokeFailed = Base + 6;

    /// <summary>
    /// A turn to write counters or sequences that no write used could not be deleted, and etcd deletes it when its
    /// lease ends.
    /// </summary>
    public const int TurnReleaseFailed = Base + 7;
}
