// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Expiry;

/// <summary>
/// When the sweeper sweeps: the time from its start to the first sweep, then the time between two sweeps. Each is set
/// by its name, so the two times can't be passed in each other's place.
/// </summary>
// ADR-1041 rule 7.
internal readonly record struct ConsulSweepSchedule
{
    /// <summary>
    /// Gets the time from the start to the first sweep.
    /// </summary>
    public required TimeSpan FirstDelay { get; init; }

    /// <summary>
    /// Gets the time between two sweeps.
    /// </summary>
    public required TimeSpan Interval { get; init; }
}
