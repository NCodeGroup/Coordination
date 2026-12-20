// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination;

/// <summary>
/// The profiles that the etcd provider supports.
/// </summary>
/// <remarks>
/// A profile holds a consistency that the deployment must make true: the probe checks what it can, and the host
/// chooses the profile that its deployment satisfies. The provider's declaration names the profile; each primitive,
/// once its story builds it, declares the profile's consistency and <c>durability.durable</c>, and until then is
/// declared unsupported.
/// </remarks>
public static class EtcdProfiles
{
    // ADR-1047 rule 8.
    /// <summary>
    /// Gets the profile for a cluster of at least three voting members. This is the default profile.
    /// </summary>
    /// <remarks>
    /// Its consistency is <c>consistency.linearizable-across-failover</c>, and it requires three voting members, so
    /// operations stay linearizable when a member fails.
    /// </remarks>
    public static EtcdProfile Cluster { get; } =
        new("etcd-cluster", Guarantees.LinearizableAcrossFailover, minimumVotingMembers: 3);

    // ADR-1047 rule 8.
    /// <summary>
    /// Gets the profile for a single member.
    /// </summary>
    /// <remarks>
    /// Its consistency is <c>consistency.linearizable-until-failover</c>, and it requires one voting member, so
    /// operations are linearizable only while that member runs.
    /// </remarks>
    public static EtcdProfile SingleMember { get; } =
        new("etcd-single-member", Guarantees.LinearizableUntilFailover, minimumVotingMembers: 1);
}
