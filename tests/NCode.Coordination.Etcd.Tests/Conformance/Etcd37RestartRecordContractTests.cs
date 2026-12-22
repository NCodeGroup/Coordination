// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Testing;

namespace NCode.Coordination.Etcd.Tests.Conformance;

/// <summary>
/// Runs the record contract suite against a cluster of three members of etcd 3.7 of the class's own, whose
/// dropped-connection run also restarts the cluster's leader.
/// </summary>
public sealed class Etcd37RestartRecordContractTests(EtcdRestartCluster37 cluster)
    : RecordContractTests,
        IClassFixture<EtcdRestartCluster37>
{
    /// <inheritdoc />
    protected override ValueTask<ConformanceTarget> CreateTargetAsync(
        CancellationToken cancellationToken
    ) => EtcdConformance.CreateFaultTargetAsync(cluster, cancellationToken);
}
