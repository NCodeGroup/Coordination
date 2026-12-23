// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

[assembly: AssemblyFixture(typeof(NCode.Coordination.Etcd.Tests.Servers.EtcdServers))]

namespace NCode.Coordination.Etcd.Tests.Servers;

/// <summary>
/// Starts, per etcd release, one member with authentication and a cluster of three without, in Docker for the whole
/// test run, when <see cref="EnvironmentVariable"/> is <c>docker</c>.
/// </summary>
public sealed class EtcdServers : IAsyncLifetime
{
    /// <summary>
    /// The environment variable that turns the server tests on when its value is <c>docker</c>.
    /// </summary>
    public const string EnvironmentVariable = "NCODE_COORDINATION_ETCD_SERVERS";

    /// <summary>
    /// The number of members of a cluster.
    /// </summary>
    private const int ClusterMemberCount = 3;

    /// <summary>
    /// Gets a value indicating whether the server tests run.
    /// </summary>
    public static bool Enabled =>
        Environment.GetEnvironmentVariable(EnvironmentVariable) == "docker";

    /// <summary>
    /// Gets or sets the member with authentication of etcd 3.7, or null when it is not started.
    /// </summary>
    private EtcdCluster? Single37 { get; set; }

    /// <summary>
    /// Gets or sets the cluster of three members without authentication of etcd 3.7, or null when it is not started.
    /// </summary>
    private EtcdCluster? Cluster37 { get; set; }

    /// <summary>
    /// Gets or sets the member with authentication of etcd 3.5, or null when it is not started.
    /// </summary>
    private EtcdCluster? Single35 { get; set; }

    /// <summary>
    /// Gets or sets the cluster of three members without authentication of etcd 3.5, or null when it is not started.
    /// </summary>
    private EtcdCluster? Cluster35 { get; set; }

    /// <summary>
    /// Gets the member with authentication of a release.
    /// </summary>
    /// <param name="release">
    /// The release, <see cref="EtcdImages.Release37"/> or <see cref="EtcdImages.Release35"/>.
    /// </param>
    /// <returns>The single member of the release.</returns>
    internal EtcdCluster Single(string release) =>
        Started(release == EtcdImages.Release37 ? Single37 : Single35, release);

    /// <summary>
    /// Gets the cluster of three members without authentication of a release.
    /// </summary>
    /// <param name="release">
    /// The release, <see cref="EtcdImages.Release37"/> or <see cref="EtcdImages.Release35"/>.
    /// </param>
    /// <returns>The cluster of the release.</returns>
    internal EtcdCluster Cluster(string release) =>
        Started(release == EtcdImages.Release37 ? Cluster37 : Cluster35, release);

    /// <summary>
    /// Returns a cluster of a release that the tests run against, once it is started.
    /// </summary>
    /// <param name="cluster">The cluster, or null when it is not started.</param>
    /// <param name="release">The release of the cluster.</param>
    /// <returns>The cluster.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The tests don't run against the release.</exception>
    /// <exception cref="InvalidOperationException">The cluster is not started.</exception>
    private static EtcdCluster Started(EtcdCluster? cluster, string release)
    {
        // Throws ArgumentOutOfRangeException for a release that the tests don't run against.
        _ = EtcdImages.Of(release);

        return cluster ?? throw new InvalidOperationException("The etcd servers are not started.");
    }

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        if (!Enabled)
        {
            return;
        }

        var image37 = EtcdImages.Of(EtcdImages.Release37);
        var image35 = EtcdImages.Of(EtcdImages.Release35);
        var single37 = EtcdCluster.StartAuthenticatedAsync(image37, 1, CancellationToken.None);
        var cluster37 = EtcdCluster.StartAsync(image37, ClusterMemberCount, CancellationToken.None);
        var single35 = EtcdCluster.StartAuthenticatedAsync(image35, 1, CancellationToken.None);
        var cluster35 = EtcdCluster.StartAsync(image35, ClusterMemberCount, CancellationToken.None);
        Task[] starts =
        [
            AssignAsync(single37, cluster => Single37 = cluster).AsTask(),
            AssignAsync(cluster37, cluster => Cluster37 = cluster).AsTask(),
            AssignAsync(single35, cluster => Single35 = cluster).AsTask(),
            AssignAsync(cluster35, cluster => Cluster35 = cluster).AsTask(),
        ];

        // Task.WhenAll completes only once every start has, failed or not, so each cluster that started is kept
        // before a failed start disposes the kept ones.
        try
        {
            await Task.WhenAll(starts);
        }
        catch (Exception exception)
        {
            await DisposeStartedAsync(exception);
            throw;
        }
    }

    /// <summary>
    /// Waits for a cluster to start and keeps it.
    /// </summary>
    /// <param name="start">The start of the cluster.</param>
    /// <param name="assign">Keeps the started cluster.</param>
    /// <returns>A task that completes when the cluster is kept.</returns>
    private static async ValueTask AssignAsync(
        ValueTask<EtcdCluster> start,
        Action<EtcdCluster> assign
    )
    {
        var cluster = await start;
        assign(cluster);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => DisposeStartedAsync(null);

    /// <summary>
    /// Disposes each cluster that started, each one even when another fails to dispose.
    /// </summary>
    /// <param name="failure">The failure of the start that the disposal follows, or null when there is none.</param>
    /// <returns>A task that completes when each started cluster is disposed.</returns>
    private async ValueTask DisposeStartedAsync(Exception? failure)
    {
        EtcdCluster?[] clusters = [Single37, Cluster37, Single35, Cluster35];
        Single37 = null;
        Cluster37 = null;
        Single35 = null;
        Cluster35 = null;
        var started = clusters.OfType<EtcdCluster>();

        await EtcdDisposal.DisposeEachAsync(started, failure, TimeProvider.System);
    }
}
