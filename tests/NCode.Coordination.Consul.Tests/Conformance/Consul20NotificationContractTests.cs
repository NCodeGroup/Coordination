// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Testing;

namespace NCode.Coordination.Consul.Tests.Conformance;

/// <summary>
/// Runs the notification contract suite against one Consul 2.0 server with ACLs, under the single-server profile.
/// </summary>
public sealed class Consul20NotificationContractTests(ConsulServers servers)
    : NotificationContractTests
{
    /// <inheritdoc />
    protected override ValueTask<ConformanceTarget> CreateTargetAsync(
        CancellationToken cancellationToken
    ) =>
        ConsulConformance.CreateSingleTargetAsync(
            servers,
            ConsulImages.Release20,
            cancellationToken
        );
}
