// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Expiry;

/// <summary>
/// Turns a time to live into the deadline that a stored entry carries in its flags, and finds the bucket of the expiry
/// index that holds the deadline.
/// </summary>
// ADR-1041 rules 6 and 7.
internal static class ConsulDeadline
{
    /// <summary>
    /// The milliseconds of a bucket of the expiry index, which is ten seconds wide.
    /// </summary>
    public const ulong BucketMilliseconds = 10_000;

    /// <summary>
    /// The seconds that a bucket of the expiry index is named by, a multiple of ten.
    /// </summary>
    public const long BucketSeconds = 10;

    /// <summary>
    /// Returns the current time as Unix milliseconds.
    /// </summary>
    /// <param name="timeProvider">The clock of the caller.</param>
    /// <returns>The milliseconds since 1970-01-01T00:00:00Z.</returns>
    /// <exception cref="ArgumentNullException">The time provider is null.</exception>
    public static long Now(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        return timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
    }

    /// <summary>
    /// Returns the deadline of a time to live that starts now.
    /// </summary>
    /// <param name="nowMilliseconds">The current time as Unix milliseconds.</param>
    /// <param name="timeToLive">The time to live.</param>
    /// <returns>The Unix milliseconds of now plus the duration rounded up to the millisecond.</returns>
    /// <exception cref="ArgumentNullException">The time to live is null.</exception>
    public static ulong From(long nowMilliseconds, TimeToLive timeToLive)
    {
        ArgumentNullException.ThrowIfNull(timeToLive);

        var ticks = timeToLive.Duration.Ticks;
        var milliseconds = ticks / TimeSpan.TicksPerMillisecond;

        if (ticks % TimeSpan.TicksPerMillisecond != 0)
        {
            milliseconds++;
        }

        return (ulong)(nowMilliseconds + milliseconds);
    }

    /// <summary>
    /// Returns whether a deadline has passed.
    /// </summary>
    /// <param name="flags">The flags of the entry, which hold its deadline, or 0 when it has none.</param>
    /// <param name="nowMilliseconds">The current time as Unix milliseconds.</param>
    /// <returns>True when the flags are not 0 and at most now.</returns>
    public static bool IsPast(ulong flags, long nowMilliseconds) =>
        flags != 0 && flags <= (ulong)nowMilliseconds;

    /// <summary>
    /// Returns the bucket of the expiry index that holds a deadline.
    /// </summary>
    /// <param name="deadline">The deadline as Unix milliseconds.</param>
    /// <returns>The deadline rounded up to the next multiple of ten seconds, in seconds.</returns>
    public static long BucketOf(ulong deadline) =>
        (long)((deadline + (BucketMilliseconds - 1)) / BucketMilliseconds) * BucketSeconds;
}
