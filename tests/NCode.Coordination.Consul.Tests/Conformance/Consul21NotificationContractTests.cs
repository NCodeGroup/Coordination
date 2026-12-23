// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Testing;

namespace NCode.Coordination.Consul.Tests.Conformance;

/// <summary>
/// Runs the notification contract suite against a cluster of three Consul 2.1 servers, under the cluster profile.
/// </summary>
public sealed class Consul21NotificationContractTests(ConsulServers servers)
    : NotificationContractTests
{
    /// <inheritdoc />
    protected override ValueTask<ConformanceTarget> CreateTargetAsync(
        CancellationToken cancellationToken
    ) =>
        ConsulConformance.CreateClusterTargetAsync(
            servers,
            ConsulImages.Release21,
            cancellationToken
        );
}
