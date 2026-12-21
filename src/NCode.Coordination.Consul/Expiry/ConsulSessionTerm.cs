// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;

namespace NCode.Coordination.Consul.Expiry;

/// <summary>
/// Turns a time to live into the whole seconds of a Consul session and writes them as the session's time to live.
/// </summary>
// ADR-1042 rule 1.
internal static class ConsulSessionTerm
{
    /// <summary>
    /// The fewest seconds of a session, since Consul refuses a time to live below 10 seconds.
    /// </summary>
    public const long MinimumSeconds = 10;

    /// <summary>
    /// The most seconds of a session, since Consul refuses a time to live above 86,400 seconds.
    /// </summary>
    public const long MaximumSeconds = 86_400;

    /// <summary>
    /// Returns the seconds of the session for a time to live.
    /// </summary>
    /// <param name="timeToLive">The time to live.</param>
    /// <returns>The time to live rounded up to whole seconds, and at least <see cref="MinimumSeconds"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The time to live is zero or less.</exception>
    /// <exception cref="CoordinationException">
    /// The rounded seconds exceed <see cref="MaximumSeconds"/>: a known limit-exceeded failure.
    /// </exception>
    public static long ToSeconds(TimeSpan timeToLive)
    {
        if (timeToLive <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeToLive),
                timeToLive,
                "A time to live is more than zero."
            );
        }

        var whole = timeToLive.Ticks / TimeSpan.TicksPerSecond;
        var rounded = timeToLive.Ticks % TimeSpan.TicksPerSecond == 0 ? whole : whole + 1;

        if (rounded > MaximumSeconds)
        {
            var asked = rounded.ToString("N0", CultureInfo.InvariantCulture);

            throw new CoordinationException(
                CoordinationErrorCodes.LimitExceeded,
                false,
                "A Consul session lives at most 86,400 seconds, and " + asked + " were asked for."
            );
        }

        return Math.Max(MinimumSeconds, rounded);
    }

    /// <summary>
    /// Returns the time to live of a session as Consul's JSON writes it.
    /// </summary>
    /// <param name="seconds">The seconds of the session.</param>
    /// <returns>The seconds followed by <c>s</c>, such as <c>10s</c>.</returns>
    public static string Format(long seconds) =>
        seconds.ToString(CultureInfo.InvariantCulture) + "s";
}
