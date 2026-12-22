// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Testing;

namespace NCode.Coordination.Etcd.Tests.Conformance;

/// <summary>
/// Runs the notification contract suite against a cluster of three members of etcd 3.5 of the class's own, whose
/// dropped-connection run also fails the cluster over to another leader.
/// </summary>
public sealed class Etcd35FailoverNotificationContractTests(EtcdFailoverCluster35 cluster)
    : NotificationContractTests,
        IClassFixture<EtcdFailoverCluster35>
{
    /// <inheritdoc />
    protected override ValueTask<ConformanceTarget> CreateTargetAsync(
        CancellationToken cancellationToken
    ) => EtcdConformance.CreateFaultTargetAsync(cluster, cancellationToken);
}
