// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Leases;

/// <summary>
/// Turns a time to live into the whole seconds of an etcd lease and the window in which a granted lease may be reused.
/// </summary>
// ADR-1049 rule 6.
internal static class EtcdLeaseTerm
{
    /// <summary>
    /// The fewest seconds of a lease, since etcd grants 2 seconds when asked for 0 or 1.
    /// </summary>
    public const long MinimumSeconds = 2;

    /// <summary>
    /// The most seconds that a granted lease may have beyond the seconds a write asks for and still be reused.
    /// </summary>
    public const long MaxReuseWindowSeconds = 60;

    /// <summary>
    /// The divisor of a write's seconds that gives the reuse window: a granted lease may have an eighth more.
    /// </summary>
    public const long ReuseWindowDivisor = 8;

    /// <summary>
    /// Returns the seconds of the lease for a time to live.
    /// </summary>
    /// <param name="timeToLive">The time to live.</param>
    /// <returns>The time to live rounded up to whole seconds, and at least <see cref="MinimumSeconds"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The time to live is zero or less.</exception>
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

        return Math.Max(MinimumSeconds, rounded);
    }

    /// <summary>
    /// Returns how many seconds more than a write asks for a granted lease may have and still be reused.
    /// </summary>
    /// <param name="seconds">The seconds the write asks for.</param>
    /// <returns>An eighth of the seconds, and at most <see cref="MaxReuseWindowSeconds"/>.</returns>
    public static long ReuseWindowSeconds(long seconds) =>
        Math.Min(seconds / ReuseWindowDivisor, MaxReuseWindowSeconds);
}
