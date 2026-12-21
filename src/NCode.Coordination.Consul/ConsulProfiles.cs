// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination;

/// <summary>
/// The profiles that the Consul provider supports.
/// </summary>
/// <remarks>
/// A profile holds a consistency and a durability that the deployment must make true: the probe checks what it can,
/// and the host chooses the profile that its deployment satisfies. The provider's declaration names the profile; each
/// primitive, once its story builds it, declares the profile's consistency and durability, and until then is declared
/// unsupported.
/// </remarks>
public static class ConsulProfiles
{
    /// <summary>
    /// Gets the profile for a cluster of at least three servers. This is the default profile.
    /// </summary>
    /// <remarks>
    /// Its consistency is <c>consistency.linearizable-across-failover</c> and its durability is
    /// <c>durability.durable</c>, and it requires three servers, so operations stay linearizable when a server fails.
    /// </remarks>
    public static ConsulProfile Cluster { get; } =
        new(
            "consul-cluster",
            Guarantees.LinearizableAcrossFailover,
            Guarantees.Durable,
            minimumServers: 3
        );

    /// <summary>
    /// Gets the profile for a single server.
    /// </summary>
    /// <remarks>
    /// Its consistency is <c>consistency.linearizable-until-failover</c> and its durability is
    /// <c>durability.durable</c>, and it requires one server, so operations are linearizable only while that server
    /// runs.
    /// </remarks>
    public static ConsulProfile SingleServer { get; } =
        new(
            "consul-single-server",
            Guarantees.LinearizableUntilFailover,
            Guarantees.Durable,
            minimumServers: 1
        );
}
