// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Testing;

namespace NCode.Coordination.Etcd.Tests.Conformance;

/// <summary>
/// Runs the counter contract suite against a cluster of three etcd 3.7 members, under the cluster profile.
/// </summary>
public sealed class Etcd37CounterContractTests(EtcdServers servers) : CounterContractTests
{
    /// <inheritdoc />
    protected override ValueTask<ConformanceTarget> CreateTargetAsync(
        CancellationToken cancellationToken
    ) => EtcdConformance.CreateClusterTargetAsync(servers, EtcdImages.Release37, cancellationToken);
}
