// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Testing;

namespace NCode.Coordination.Etcd.Tests.Conformance;

/// <summary>
/// Runs the notification contract suite against a cluster of three etcd 3.7 members, under the cluster profile.
/// </summary>
public sealed class Etcd37NotificationContractTests(EtcdServers servers) : NotificationContractTests
{
    /// <inheritdoc />
    protected override ValueTask<ConformanceTarget> CreateTargetAsync(
        CancellationToken cancellationToken
    ) => EtcdConformance.CreateClusterTargetAsync(servers, EtcdImages.Release37, cancellationToken);
}
