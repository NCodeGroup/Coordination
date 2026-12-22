// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Testing;

namespace NCode.Coordination.Consul.Tests.Conformance;

/// <summary>
/// Runs the claim contract suite against one Consul 2.0 server with ACLs, under the single-server profile.
/// </summary>
public sealed class Consul20ClaimContractTests(ConsulServers servers) : ClaimContractTests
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
