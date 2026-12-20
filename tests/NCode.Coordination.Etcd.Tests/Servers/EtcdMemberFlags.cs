// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Tests.Servers;

/// <summary>
/// The values of a test cluster's member that its etcd command line names: the member's own name and the cluster
/// that it starts with.
/// </summary>
/// <param name="Name">The name and network alias of the member, such as <c>m0</c>.</param>
/// <param name="InitialCluster">The <c>--initial-cluster</c> value, which names every member.</param>
/// <param name="ClusterToken">The <c>--initial-cluster-token</c> value.</param>
internal readonly record struct EtcdMemberFlags(
    string Name,
    string InitialCluster,
    string ClusterToken
);
