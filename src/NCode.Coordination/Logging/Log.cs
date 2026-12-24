// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Logging;

namespace NCode.Coordination.Logging;

/// <summary>
/// The core library's source-generated log messages. No message carries a keyspace, key or segment, since they can
/// name a tenant.
/// </summary>
// ADR-1035 rule 4 and ADR-1062 rule 3.
internal static partial class Log
{
    /// <summary>
    /// Logs that a recipe could not give back a lease it held, which then ends with its time to live or its session.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="exception">The failure.</param>
    [LoggerMessage(
        EventId = EventIds.LeaseReleaseFailed,
        Level = LogLevel.Warning,
        Message = "A recipe could not give back a lease; the lease ends with its time to live or its session."
    )]
    public static partial void LeaseReleaseFailed(this ILogger logger, Exception exception);

    /// <summary>
    /// Logs that a singleton could not give up a leadership it held, which then ends with its session.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="exception">The failure.</param>
    [LoggerMessage(
        EventId = EventIds.LeadershipResignFailed,
        Level = LogLevel.Warning,
        Message = "A singleton could not give up its leadership; the leadership ends with its session."
    )]
    public static partial void LeadershipResignFailed(this ILogger logger, Exception exception);

    /// <summary>
    /// Logs that a singleton's watch of its leadership failed, so it stopped its work and campaigns again.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="exception">The failure.</param>
    [LoggerMessage(
        EventId = EventIds.LeadershipWatchFailed,
        Level = LogLevel.Warning,
        Message = "A singleton's watch of its leadership failed; it stopped its work and campaigns again."
    )]
    public static partial void LeadershipWatchFailed(this ILogger logger, Exception exception);
}
