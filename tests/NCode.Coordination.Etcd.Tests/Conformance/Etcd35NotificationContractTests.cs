// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Testing;

namespace NCode.Coordination.Etcd.Tests.Conformance;

/// <summary>
/// Runs the notification contract suite against one authenticated etcd 3.5 member, under the single-member profile.
/// </summary>
public sealed class Etcd35NotificationContractTests(EtcdServers servers) : NotificationContractTests
{
    /// <inheritdoc />
    protected override ValueTask<ConformanceTarget> CreateTargetAsync(
        CancellationToken cancellationToken
    ) => EtcdConformance.CreateSingleTargetAsync(servers, EtcdImages.Release35, cancellationToken);
}
