// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Logging;

/// <summary>
/// Names the event ids of the core library's log messages, which are append-only.
/// </summary>
// ADR-1035 rule 2 and ADR-1062 rule 2.
internal static class EventIds
{
    /// <summary>
    /// The first id of the core library's band, which spans 1000 to 1999.
    /// </summary>
    public const int Base = 1000;

    /// <summary>
    /// A recipe could not give back a lease it held.
    /// </summary>
    public const int LeaseReleaseFailed = Base + 1;

    /// <summary>
    /// A singleton could not give up a leadership it held.
    /// </summary>
    public const int LeadershipResignFailed = Base + 2;

    /// <summary>
    /// A singleton's watch of its leadership failed.
    /// </summary>
    public const int LeadershipWatchFailed = Base + 3;
}
