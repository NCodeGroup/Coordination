// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Testing;

namespace NCode.Coordination.Consul.Tests.Conformance;

/// <summary>
/// Runs the notification contract suite against a cluster of three Consul 2.1 servers that its collection shares, whose
/// dropped-connection run also fails the cluster over to another leader.
/// </summary>
[Collection(ConsulFailoverClasses21.Name)]
public sealed class Consul21FailoverNotificationContractTests(ConsulFailoverCluster21 cluster)
    : NotificationContractTests
{
    /// <inheritdoc />
    protected override ValueTask<ConformanceTarget> CreateTargetAsync(
        CancellationToken cancellationToken
    ) => ConsulConformance.CreateFaultTargetAsync(cluster, cancellationToken);
}
