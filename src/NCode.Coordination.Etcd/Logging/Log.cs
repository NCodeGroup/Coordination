// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Logging;

namespace NCode.Coordination.Etcd.Logging;

/// <summary>
/// The etcd provider's source-generated log messages. No message carries a keyspace, key, segment or topic, since they
/// can name a tenant. An entry that carries a failure as its exception carries the failure's own message too, which
/// can name the endpoint that failed.
/// </summary>
// ADR-1035 rule 4.
internal static partial class Log
{
    /// <summary>
    /// Logs that a watch's stream failed, or could not be opened, and that the watch opens it again from the revision
    /// after the last change it delivered.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="exception">The failure.</param>
    [LoggerMessage(
        EventId = EventIds.WatchStreamFailed,
        Level = LogLevel.Warning,
        Message = "A watch's stream to etcd failed; the watch opens it again from the revision after the last change it delivered."
    )]
    public static partial void WatchStreamFailed(this ILogger logger, Exception exception);

    /// <summary>
    /// Logs that a watch's periodic check could not read etcd and that the watch moves its stream to the next endpoint.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="exception">The failure.</param>
    [LoggerMessage(
        EventId = EventIds.WatchCheckFailed,
        Level = LogLevel.Warning,
        Message = "A watch's check could not read etcd; the watch moves its stream to the next endpoint."
    )]
    public static partial void WatchCheckFailed(this ILogger logger, Exception exception);

    /// <summary>
    /// Logs that a watch's stream fell behind etcd between two checks and that the watch moves it to the next endpoint.
    /// </summary>
    /// <param name="logger">The logger.</param>
    [LoggerMessage(
        EventId = EventIds.WatchStreamStalled,
        Level = LogLevel.Warning,
        Message = "A watch's stream delivered no change up to the revision its last check found; the watch moves it to the next endpoint."
    )]
    public static partial void WatchStreamStalled(this ILogger logger);

    /// <summary>
    /// Logs that a watch's stream carried a response longer than the limit and that the watch reads its keys again
    /// and resyncs.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="exception">The failure.</param>
    [LoggerMessage(
        EventId = EventIds.WatchResponseTooLong,
        Level = LogLevel.Warning,
        Message = "A watch's stream carried a response longer than the limit; the watch reads its keys again and resyncs."
    )]
    public static partial void WatchResponseTooLong(this ILogger logger, Exception exception);

    /// <summary>
    /// Logs that a watch's stream carried a change without its key and that the watch reads its keys again and
    /// resyncs.
    /// </summary>
    /// <param name="logger">The logger.</param>
    [LoggerMessage(
        EventId = EventIds.WatchEventUnreadable,
        Level = LogLevel.Warning,
        Message = "A watch's stream carried a change without its key; the watch reads its keys again and resyncs."
    )]
    public static partial void WatchEventUnreadable(this ILogger logger);
}
