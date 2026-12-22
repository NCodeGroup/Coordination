// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;

namespace NCode.Coordination.Consul.Expiry;

/// <summary>
/// Turns a time to live into the whole seconds of a Consul session, writes them as the session's time to live, and
/// reads the time to live that Consul gives a session back.
/// </summary>
// ADR-1042 rules 1 and 2.
internal static partial class ConsulSessionTerm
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
    /// Gets the pattern of a duration as Consul writes one: one or more amounts, each of up to nine digits with up to
    /// nine more after a point, followed by its unit, <c>h</c>, <c>m</c>, <c>s</c> or <c>ms</c>.
    /// </summary>
    [GeneratedRegex(@"^(?:(?<amount>[0-9]{1,9}(?:\.[0-9]{1,9})?)(?<unit>h|ms|m|s))+\z")]
    private static partial Regex DurationPattern { get; }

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
            var message = string.Create(
                CultureInfo.InvariantCulture,
                $"A Consul session lives at most {MaximumSeconds:N0} seconds, and {rounded:N0} were asked for."
            );

            throw new CoordinationException(CoordinationErrorCodes.LimitExceeded, false, message);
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

    /// <summary>
    /// Reads a session's time to live as Consul writes it, such as <c>10s</c>, or <c>1m30s</c> for a longer one that
    /// Consul gives under load.
    /// </summary>
    /// <param name="text">The time to live as Consul wrote it, or null when its answer held none.</param>
    /// <param name="timeToLive">The time to live, or null when the method returns false.</param>
    /// <returns>
    /// True when the text is a duration of hours, minutes, seconds and milliseconds above zero and at most the longest
    /// time to live; otherwise false.
    /// </returns>
    public static bool TryParse(string? text, [NotNullWhen(true)] out TimeToLive? timeToLive)
    {
        timeToLive = null;
        if (text is null)
        {
            return false;
        }

        var match = DurationPattern.Match(text);
        if (!match.Success)
        {
            return false;
        }

        var amounts = match.Groups["amount"].Captures;
        var units = match.Groups["unit"].Captures;
        decimal ticks = 0;
        for (var position = 0; position < amounts.Count; position++)
        {
            var amount = decimal.Parse(
                amounts[position].ValueSpan,
                NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture
            );
            ticks += amount * TicksOf(units[position].Value);
        }

        var maximum = TimeToLive.MaxDuration.Ticks;
        if (ticks <= 0 || ticks > maximum)
        {
            return false;
        }

        var duration = TimeSpan.FromTicks((long)ticks);
        timeToLive = new TimeToLive(duration);
        return true;
    }

    /// <summary>
    /// Returns the ticks of one of a duration's units.
    /// </summary>
    /// <param name="unit">The unit, <c>h</c>, <c>m</c>, <c>s</c> or <c>ms</c>.</param>
    /// <returns>The ticks of one of the unit.</returns>
    private static long TicksOf(string unit) =>
        unit switch
        {
            "h" => TimeSpan.TicksPerHour,
            "m" => TimeSpan.TicksPerMinute,
            "s" => TimeSpan.TicksPerSecond,
            _ => TimeSpan.TicksPerMillisecond,
        };
}
