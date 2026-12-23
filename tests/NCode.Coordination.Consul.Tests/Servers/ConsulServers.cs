// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

[assembly: AssemblyFixture(typeof(NCode.Coordination.Consul.Tests.Servers.ConsulServers))]

namespace NCode.Coordination.Consul.Tests.Servers;

/// <summary>
/// Starts, per Consul release, one server with ACLs and a cluster of three without, in Docker for the whole test run,
/// when <see cref="EnvironmentVariable"/> is <c>docker</c>.
/// </summary>
public sealed class ConsulServers : IAsyncLifetime
{
    /// <summary>
    /// The environment variable that turns the server tests on when its value is <c>docker</c>.
    /// </summary>
    public const string EnvironmentVariable = "NCODE_COORDINATION_CONSUL_SERVERS";

    /// <summary>
    /// The reason that a test of the servers gives when it is skipped.
    /// </summary>
    public const string SkipMessage =
        "Set " + EnvironmentVariable + "=docker to run the tests against Consul in Docker.";

    /// <summary>
    /// The number of servers of a cluster.
    /// </summary>
    private const int ClusterServerCount = 3;

    /// <summary>
    /// Gets a value indicating whether the server tests run.
    /// </summary>
    public static bool Enabled =>
        Environment.GetEnvironmentVariable(EnvironmentVariable) == "docker";

    /// <summary>
    /// Returns a cluster of a release that the tests run against, once it is started.
    /// </summary>
    /// <param name="cluster">The cluster, or null when it is not started.</param>
    /// <param name="release">The release of the cluster.</param>
    /// <returns>The cluster.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The tests don't run against the release.</exception>
    /// <exception cref="InvalidOperationException">The cluster is not started.</exception>
    private static ConsulCluster Started(ConsulCluster? cluster, string release)
    {
        // Throws ArgumentOutOfRangeException for a release that the tests don't run against.
        _ = ConsulImages.Of(release);

        return cluster
            ?? throw new InvalidOperationException("The Consul servers are not started.");
    }

    /// <summary>
    /// Waits for a cluster to start and keeps it.
    /// </summary>
    /// <param name="start">The start of the cluster.</param>
    /// <param name="assign">Keeps the started cluster.</param>
    /// <returns>A task that completes when the cluster is kept.</returns>
    private static async ValueTask AssignAsync(
        ValueTask<ConsulCluster> start,
        Action<ConsulCluster> assign
    )
    {
        var cluster = await start;
        assign(cluster);
    }

    /// <summary>
    /// Gets or sets the server with ACLs of Consul 2.1, or null when it is not started.
    /// </summary>
    private ConsulCluster? Single21 { get; set; }

    /// <summary>
    /// Gets or sets the cluster of three servers without ACLs of Consul 2.1, or null when it is not started.
    /// </summary>
    private ConsulCluster? Cluster21 { get; set; }

    /// <summary>
    /// Gets or sets the server with ACLs of Consul 2.0, or null when it is not started.
    /// </summary>
    private ConsulCluster? Single20 { get; set; }

    /// <summary>
    /// Gets or sets the cluster of three servers without ACLs of Consul 2.0, or null when it is not started.
    /// </summary>
    private ConsulCluster? Cluster20 { get; set; }

    /// <summary>
    /// Gets the server with ACLs of a release.
    /// </summary>
    /// <param name="release">
    /// The release, <see cref="ConsulImages.Release21"/> or <see cref="ConsulImages.Release20"/>.
    /// </param>
    /// <returns>The single server of the release.</returns>
    internal ConsulCluster Single(string release) =>
        Started(release == ConsulImages.Release21 ? Single21 : Single20, release);

    /// <summary>
    /// Gets the cluster of three servers without ACLs of a release.
    /// </summary>
    /// <param name="release">
    /// The release, <see cref="ConsulImages.Release21"/> or <see cref="ConsulImages.Release20"/>.
    /// </param>
    /// <returns>The cluster of the release.</returns>
    internal ConsulCluster Cluster(string release) =>
        Started(release == ConsulImages.Release21 ? Cluster21 : Cluster20, release);

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        if (!Enabled)
        {
            return;
        }

        var image21 = ConsulImages.Of(ConsulImages.Release21);
        var image20 = ConsulImages.Of(ConsulImages.Release20);
        var single21 = ConsulCluster.StartWithAclsAsync(image21, CancellationToken.None);
        var cluster21 = ConsulCluster.StartAsync(
            image21,
            ClusterServerCount,
            CancellationToken.None
        );
        var single20 = ConsulCluster.StartWithAclsAsync(image20, CancellationToken.None);
        var cluster20 = ConsulCluster.StartAsync(
            image20,
            ClusterServerCount,
            CancellationToken.None
        );
        Task[] starts =
        [
            AssignAsync(single21, cluster => Single21 = cluster).AsTask(),
            AssignAsync(cluster21, cluster => Cluster21 = cluster).AsTask(),
            AssignAsync(single20, cluster => Single20 = cluster).AsTask(),
            AssignAsync(cluster20, cluster => Cluster20 = cluster).AsTask(),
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

    /// <inheritdoc />
    public ValueTask DisposeAsync() => DisposeStartedAsync(null);

    /// <summary>
    /// Disposes each cluster that started, each one even when another fails to dispose.
    /// </summary>
    /// <param name="failure">The failure of the start that the disposal follows, or null when there is none.</param>
    /// <returns>A task that completes when each started cluster is disposed.</returns>
    private async ValueTask DisposeStartedAsync(Exception? failure)
    {
        ConsulCluster?[] clusters = [Single21, Cluster21, Single20, Cluster20];
        Single21 = null;
        Cluster21 = null;
        Single20 = null;
        Cluster20 = null;
        var started = clusters.OfType<ConsulCluster>();

        await ConsulDisposal.DisposeEachAsync(started, failure, TimeProvider.System);
    }
}
