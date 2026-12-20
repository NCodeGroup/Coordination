// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Testing;

namespace NCode.Coordination.Etcd.Tests.Conformance;

/// <summary>
/// Runs the transaction contract suite against the single member of etcd 3.5.
/// </summary>
public sealed class Etcd35TransactionContractTests(EtcdServers servers) : TransactionContractTests
{
    /// <inheritdoc />
    protected override ValueTask<ConformanceTarget> CreateTargetAsync(
        CancellationToken cancellationToken
    ) => EtcdConformance.CreateSingleTargetAsync(servers, EtcdImages.Release35, cancellationToken);
}
