// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Server;

namespace NCode.Coordination.Etcd.Tests.Servers;

/// <summary>
/// Records the ceiling of each random delay that a loop under test draws, and gives the delay that the test chose.
/// </summary>
internal sealed class EtcdRecordingJitter : IEtcdJitter
{
    /// <summary>
    /// Gets the ceiling of each delay, in the order they were drawn.
    /// </summary>
    public List<TimeSpan> Ceilings { get; } = [];

    /// <summary>
    /// Gets the delay that every draw gives: none by default.
    /// </summary>
    public TimeSpan Delay { get; init; } = TimeSpan.Zero;

    /// <inheritdoc />
    public TimeSpan Next(TimeSpan ceiling)
    {
        Ceilings.Add(ceiling);
        return Delay;
    }
}
