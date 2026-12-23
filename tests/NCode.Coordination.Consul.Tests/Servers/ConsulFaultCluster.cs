// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Tests.Servers;

/// <summary>
/// A cluster of three servers without ACLs that one test class, or one collection of test classes that run one after
/// another, owns, so that the fault its tests inject into the cluster reaches no other test, started when
/// <see cref="ConsulServers.Enabled"/> is true; each derived cluster takes its servers down and brings them back as its
/// fault does.
/// </summary>
/// <param name="release">
/// The release of the servers, <see cref="ConsulImages.Release21"/> or <see cref="ConsulImages.Release20"/>.
/// </param>
public abstract class ConsulFaultCluster(string release) : IAsyncLifetime
{
    /// <summary>
    /// The number of servers of the cluster.
    /// </summary>
    private protected const int ServerCount = 3;

    /// <summary>
    /// Gets the release of the servers.
    /// </summary>
    private string Release { get; } = release;

    /// <summary>
    /// Gets or sets the started cluster, or null before the start and after the disposal.
    /// </summary>
    private ConsulCluster? Started { get; set; }

    /// <summary>
    /// Gets the started cluster.
    /// </summary>
    /// <exception cref="InvalidOperationException">The cluster is not started.</exception>
    internal ConsulCluster Cluster =>
        Started ?? throw new InvalidOperationException("The Consul fault cluster is not started.");

    /// <summary>
    /// Takes a server down as the cluster's fault does, by a pause or a stop.
    /// </summary>
    /// <param name="index">The index of the server.</param>
    /// <param name="cancellationToken">The token that cancels the take-down.</param>
    /// <returns>A task that completes when the server is down.</returns>
    /// <exception cref="InvalidOperationException">The cluster is not started.</exception>
    internal abstract ValueTask TakeDownAsync(int index, CancellationToken cancellationToken);

    /// <summary>
    /// Brings back a server that <see cref="TakeDownAsync"/> took down, by a resume or a start.
    /// </summary>
    /// <param name="index">The index of the server.</param>
    /// <param name="cancellationToken">The token that cancels the bring-back.</param>
    /// <returns>A task that completes when the server runs again.</returns>
    /// <exception cref="InvalidOperationException">The cluster is not started.</exception>
    internal abstract ValueTask BringBackAsync(int index, CancellationToken cancellationToken);

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        if (!ConsulServers.Enabled)
        {
            return;
        }

        var image = ConsulImages.Of(Release);
        Started = await StartClusterAsync(image, CancellationToken.None);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        var started = Started;
        Started = null;
        if (started is not null)
        {
            await started.DisposeAsync();
        }
    }

    /// <summary>
    /// Starts the servers of the cluster as its fault needs them: with their data in memory for a pause, or on each
    /// container's disk for a stop and a start, which keep it.
    /// </summary>
    /// <param name="image">The image of each server.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The started cluster.</returns>
    private protected abstract ValueTask<ConsulCluster> StartClusterAsync(
        string image,
        CancellationToken cancellationToken
    );
}
