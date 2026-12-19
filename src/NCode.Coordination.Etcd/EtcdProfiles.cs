// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination;

/// <summary>
/// The profiles that the etcd provider supports.
/// </summary>
/// <remarks>
/// A profile declares a consistency that the deployment must make true: the probe checks what it can, and the host
/// chooses the profile that its deployment satisfies. Every profile declares <c>durability.durable</c>.
/// </remarks>
public static class EtcdProfiles
{
    // ADR-1047 rule 8.
    /// <summary>
    /// Gets the profile for a cluster of at least three voting members. This is the default profile.
    /// </summary>
    /// <remarks>
    /// It declares <c>consistency.linearizable-across-failover</c> and requires three voting members, so operations
    /// stay linearizable when a member fails. It also declares <c>durability.durable</c>.
    /// </remarks>
    public static EtcdProfile Cluster { get; } =
        new("etcd-cluster", Guarantees.LinearizableAcrossFailover, minimumVotingMembers: 3);

    // ADR-1047 rule 8.
    /// <summary>
    /// Gets the profile for a single member.
    /// </summary>
    /// <remarks>
    /// It declares <c>consistency.linearizable-until-failover</c> and requires one voting member, so operations are
    /// linearizable only while that member runs. It also declares <c>durability.durable</c>.
    /// </remarks>
    public static EtcdProfile SingleMember { get; } =
        new("etcd-single-member", Guarantees.LinearizableUntilFailover, minimumVotingMembers: 1);
}
