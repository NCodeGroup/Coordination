// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Testing;

/// <summary>
/// How a conformance target's server times the sessions that it ends itself: the shortest time to live that it grants
/// a session, and the longest that it takes to end a session that nobody renews.
/// </summary>
/// <remarks>
/// A target sets it on <see cref="ConformanceTarget.SessionTiming"/> when its server ends a session on a clock of its
/// own, which the target can't advance. The tests that let a session end then open it with <see cref="TimeToLive"/>
/// and wait in real time: half the time to live to show that the session is alive, and the rest of
/// <see cref="LongestEnd"/> to show that it has ended.
/// </remarks>
public sealed class SessionTiming
{
    /// <summary>
    /// The message of the failure when the longest end is shorter than the time to live.
    /// </summary>
    internal const string LongestEndMessage =
        "A session's longest end is at least its time to live, since no server ends a session before it.";

    /// <summary>
    /// Creates the timing of a server's sessions.
    /// </summary>
    /// <param name="timeToLive">The shortest time to live that the server grants a session.</param>
    /// <param name="longestEnd">
    /// The longest that a session of that time to live lasts after its opening or its last renewal: at least the time
    /// to live.
    /// </param>
    /// <exception cref="ArgumentNullException">The time to live is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The longest end is shorter than the time to live.</exception>
    public SessionTiming(TimeToLive timeToLive, TimeSpan longestEnd)
    {
        ArgumentNullException.ThrowIfNull(timeToLive);

        if (longestEnd < timeToLive.Duration)
        {
            throw new ArgumentOutOfRangeException(
                nameof(longestEnd),
                longestEnd,
                LongestEndMessage
            );
        }

        TimeToLive = timeToLive;
        LongestEnd = longestEnd;
    }

    /// <summary>
    /// Gets the shortest time to live that the server grants a session.
    /// </summary>
    public TimeToLive TimeToLive { get; }

    /// <summary>
    /// Gets the longest that a session of <see cref="TimeToLive"/> lasts after its opening or its last renewal.
    /// </summary>
    public TimeSpan LongestEnd { get; }

    /// <summary>
    /// Gets how long a test waits to show that a session it opened or renewed is still alive: half its time to live.
    /// </summary>
    internal TimeSpan StillAlive => TimeToLive.Duration / 2;

    /// <summary>
    /// Gets how long a test waits before it renews a session ahead of its time to live: three quarters of it.
    /// </summary>
    internal TimeSpan BeforeExpiry => TimeToLive.Duration * 3 / 4;

    /// <summary>
    /// Gets how long a test waits, after <see cref="StillAlive"/>, for the server to have ended the session: the rest
    /// of <see cref="LongestEnd"/>.
    /// </summary>
    internal TimeSpan PastExpiry => LongestEnd - StillAlive;
}
