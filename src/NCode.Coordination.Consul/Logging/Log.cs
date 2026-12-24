// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Logging;

namespace NCode.Coordination.Consul.Logging;

/// <summary>
/// The Consul provider's source-generated log messages. No message carries a keyspace, key, segment, channel or
/// topic, since they can name a tenant.
/// </summary>
internal static partial class Log
{
    /// <summary>
    /// Logs that a whole sweep failed and that the next sweep runs it again.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="exception">The failure.</param>
    [LoggerMessage(
        EventId = EventIds.SweepFailed,
        Level = LogLevel.Warning,
        Message = "The expiry sweep failed; the next sweep runs it again."
    )]
    public static partial void SweepFailed(this ILogger logger, Exception exception);

    /// <summary>
    /// Logs that a whole sweep failed unexpectedly and that the next sweep runs it again.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="exception">The failure.</param>
    [LoggerMessage(
        EventId = EventIds.SweepFaulted,
        Level = LogLevel.Error,
        Message = "The expiry sweep failed unexpectedly; the next sweep runs it again."
    )]
    public static partial void SweepFaulted(this ILogger logger, Exception exception);

    /// <summary>
    /// Logs that the pass of one keyspace of the sweep failed and that the next sweep runs it again.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="exception">The failure.</param>
    [LoggerMessage(
        EventId = EventIds.SweepPassFailed,
        Level = LogLevel.Warning,
        Message = "The expiry sweep's pass of a keyspace failed; the next sweep runs it again."
    )]
    public static partial void SweepPassFailed(this ILogger logger, Exception exception);

    /// <summary>
    /// Logs that the pass of one keyspace of the sweep failed unexpectedly and that the next sweep runs it again.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="exception">The failure.</param>
    [LoggerMessage(
        EventId = EventIds.SweepPassFaulted,
        Level = LogLevel.Error,
        Message = "The expiry sweep's pass of a keyspace failed unexpectedly; the next sweep runs it again."
    )]
    public static partial void SweepPassFaulted(this ILogger logger, Exception exception);

    /// <summary>
    /// Logs that the sweep found a set's key holding a value the provider didn't write, and deletes the set's expired
    /// members without lowering its count.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="exception">The failure of the value's read.</param>
    [LoggerMessage(
        EventId = EventIds.SweepCountUnreadable,
        Level = LogLevel.Warning,
        Message = "The expiry sweep found a set's key holding a value the provider didn't write; it deletes the set's expired members without lowering its count."
    )]
    public static partial void SweepCountUnreadable(this ILogger logger, Exception exception);

    /// <summary>
    /// Logs that a loop's blocking read failed as unavailable, and that the loop reads again from the index of its last
    /// answer after a pause.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="exception">The failure.</param>
    [LoggerMessage(
        EventId = EventIds.WatchReadFailed,
        Level = LogLevel.Warning,
        Message = "A blocking read of a watched key failed; the read is made again from the index of the last answer after a pause."
    )]
    public static partial void WatchReadFailed(this ILogger logger, Exception exception);

    /// <summary>
    /// Logs that a session that held a turn to write couldn't be destroyed, so other writers wait until it ends with
    /// its time to live.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="exception">The failure.</param>
    [LoggerMessage(
        EventId = EventIds.TurnNotGivenUp,
        Level = LogLevel.Warning,
        Message = "A session that held a turn to write couldn't be destroyed; other writers wait until it ends with its time to live."
    )]
    public static partial void TurnNotGivenUp(this ILogger logger, Exception exception);
}
