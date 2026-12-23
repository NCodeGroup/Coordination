// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Tests.Servers;

/// <summary>
/// A cluster of three servers of Consul 2.0 that a collection of test classes owns, whose fault stops the leader and
/// starts it again.
/// </summary>
public sealed class ConsulRestartCluster20() : ConsulFaultCluster(ConsulImages.Release20)
{
    /// <inheritdoc />
    internal override ValueTask TakeDownAsync(int index, CancellationToken cancellationToken) =>
        Cluster.StopAsync(index, cancellationToken);

    /// <inheritdoc />
    internal override ValueTask BringBackAsync(int index, CancellationToken cancellationToken) =>
        Cluster.StartAgainAsync(index, cancellationToken);

    /// <inheritdoc />
    private protected override ValueTask<ConsulCluster> StartClusterAsync(
        string image,
        CancellationToken cancellationToken
    ) => ConsulCluster.StartOnDiskAsync(image, ServerCount, cancellationToken);
}
