// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Logging;

/// <summary>
/// Names the event ids of the Consul provider's log messages, which are append-only.
/// </summary>
internal static class EventIds
{
    /// <summary>
    /// The first id of the Consul provider's band, which spans 6000 to 6999.
    /// </summary>
    public const int Base = 6000;

    /// <summary>
    /// A whole sweep of the expired keys failed with a coordination failure.
    /// </summary>
    public const int SweepFailed = Base + 1;

    /// <summary>
    /// A whole sweep of the expired keys failed unexpectedly.
    /// </summary>
    public const int SweepFaulted = Base + 2;

    /// <summary>
    /// The pass of one keyspace of the sweep failed with a coordination failure.
    /// </summary>
    public const int SweepPassFailed = Base + 3;

    /// <summary>
    /// The pass of one keyspace of the sweep failed unexpectedly.
    /// </summary>
    public const int SweepPassFaulted = Base + 4;

    /// <summary>
    /// The sweep found a set's key holding a value the provider didn't write, and deletes the set's expired members
    /// without lowering its count.
    /// </summary>
    public const int SweepCountUnreadable = Base + 5;

    /// <summary>
    /// A loop's blocking read failed as unavailable, and the loop reads again from the index of its last answer.
    /// </summary>
    public const int WatchReadFailed = Base + 6;

    /// <summary>
    /// A session that held a turn to write couldn't be destroyed, and ends with its time to live.
    /// </summary>
    public const int TurnNotGivenUp = Base + 7;
}
