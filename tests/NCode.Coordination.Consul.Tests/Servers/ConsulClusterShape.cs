// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Tests.Servers;

/// <summary>
/// What the servers of one test cluster are started from.
/// </summary>
/// <param name="Image">The image of each server.</param>
/// <param name="ServerCount">The number of servers.</param>
internal readonly record struct ConsulClusterShape(string Image, int ServerCount)
{
    /// <summary>
    /// Gets a value indicating whether each server turns ACLs on.
    /// </summary>
    public bool WithAcls { get; init; }

    /// <summary>
    /// Gets a value indicating whether each server keeps its data directory on its container's disk, so that a stop and
    /// a start of the server keep its data, or else in memory.
    /// </summary>
    public bool OnDisk { get; init; }
}
