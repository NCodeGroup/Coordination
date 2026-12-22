// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Tests.Servers;

/// <summary>
/// A cluster of three members without authentication that one test class owns, so that the fault its tests inject
/// into the cluster reaches no other test, started when <see cref="EtcdServers.Enabled"/> is true.
/// </summary>
/// <param name="release">
/// The release of the members, <see cref="EtcdImages.Release37"/> or <see cref="EtcdImages.Release35"/>.
/// </param>
/// <param name="restartsLeader">
/// Whether the fault stops the leader and starts it again, so each member keeps its data on disk, or else pauses the
/// leader until another member leads.
/// </param>
public abstract class EtcdFaultCluster(string release, bool restartsLeader) : IAsyncLifetime
{
    /// <summary>
    /// The number of members of the cluster.
    /// </summary>
    private const int MemberCount = 3;

    /// <summary>
    /// Gets a value indicating whether the fault stops the leader and starts it again, or else pauses it.
    /// </summary>
    internal bool RestartsLeader { get; } = restartsLeader;

    /// <summary>
    /// Gets the release of the members.
    /// </summary>
    private string Release { get; } = release;

    /// <summary>
    /// Gets or sets the started cluster, or null before the start and after the disposal.
    /// </summary>
    private EtcdCluster? Started { get; set; }

    /// <summary>
    /// Gets the started cluster.
    /// </summary>
    /// <exception cref="InvalidOperationException">The cluster is not started.</exception>
    internal EtcdCluster Cluster =>
        Started ?? throw new InvalidOperationException("The etcd fault cluster is not started.");

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        if (!EtcdServers.Enabled)
        {
            return;
        }

        var image = EtcdImages.Of(Release);
        Started = RestartsLeader
            ? await EtcdCluster.StartOnDiskAsync(image, MemberCount, CancellationToken.None)
            : await EtcdCluster.StartAsync(image, MemberCount, CancellationToken.None);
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

        // CA1816: a derived fixture may declare a finalizer, which disposal suppresses here.
        GC.SuppressFinalize(this);
    }
}
