// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Tests.Servers;

/// <summary>
/// A cluster of three servers without ACLs that one test class, or one collection of test classes that run one after
/// another, owns, so that the fault its tests inject into the cluster reaches no other test, started when
/// <see cref="ConsulServers.Enabled"/> is true.
/// </summary>
/// <param name="release">
/// The release of the servers, <see cref="ConsulImages.Release21"/> or <see cref="ConsulImages.Release20"/>.
/// </param>
/// <param name="restartsLeader">
/// Whether the fault stops the leader and starts it again, so each server keeps its data on disk, or else pauses the
/// leader until another server leads.
/// </param>
public abstract class ConsulFaultCluster(string release, bool restartsLeader) : IAsyncLifetime
{
    /// <summary>
    /// The number of servers of the cluster.
    /// </summary>
    private const int ServerCount = 3;

    /// <summary>
    /// Gets a value indicating whether the fault stops the leader and starts it again, or else pauses it.
    /// </summary>
    private bool RestartsLeader { get; } = restartsLeader;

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
    /// Takes a server down as the cluster's fault does: stops it when the fault restarts the leader, and otherwise
    /// pauses it.
    /// </summary>
    /// <param name="index">The index of the server.</param>
    /// <param name="cancellationToken">The token that cancels the stop or the pause.</param>
    /// <returns>A task that completes when the server is down.</returns>
    /// <exception cref="InvalidOperationException">The cluster is not started.</exception>
    internal ValueTask TakeDownAsync(int index, CancellationToken cancellationToken) =>
        RestartsLeader
            ? Cluster.StopAsync(index, cancellationToken)
            : Cluster.PauseAsync(index, cancellationToken);

    /// <summary>
    /// Brings back a server that <see cref="TakeDownAsync"/> took down: starts it again when the fault restarts the
    /// leader, and otherwise resumes it.
    /// </summary>
    /// <param name="index">The index of the server.</param>
    /// <param name="cancellationToken">The token that cancels the start or the resume.</param>
    /// <returns>A task that completes when the server runs again.</returns>
    /// <exception cref="InvalidOperationException">The cluster is not started.</exception>
    internal ValueTask BringBackAsync(int index, CancellationToken cancellationToken) =>
        RestartsLeader
            ? Cluster.StartAgainAsync(index, cancellationToken)
            : Cluster.UnpauseAsync(index, cancellationToken);

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        if (!ConsulServers.Enabled)
        {
            return;
        }

        var image = ConsulImages.Of(Release);
        Started = RestartsLeader
            ? await ConsulCluster.StartOnDiskAsync(image, ServerCount, CancellationToken.None)
            : await ConsulCluster.StartAsync(image, ServerCount, CancellationToken.None);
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
}
