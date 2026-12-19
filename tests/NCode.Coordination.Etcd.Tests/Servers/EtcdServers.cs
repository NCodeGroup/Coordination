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

    private EtcdCluster? Single37 { get; set; }

    private EtcdCluster? Cluster37 { get; set; }

    private EtcdCluster? Single35 { get; set; }

    private EtcdCluster? Cluster35 { get; set; }

    /// <summary>
    /// Gets the member with authentication of a release.
    /// </summary>
    /// <param name="release">The release, <see cref="EtcdImages.Release37"/> or <see cref="EtcdImages.Release35"/>.</param>
    /// <returns>The single member of the release.</returns>
    internal EtcdCluster Single(string release) =>
        Started(release == EtcdImages.Release37 ? Single37 : Single35, release);

    /// <summary>
    /// Gets the cluster of three members without authentication of a release.
    /// </summary>
    /// <param name="release">The release, <see cref="EtcdImages.Release37"/> or <see cref="EtcdImages.Release35"/>.</param>
    /// <returns>The cluster of the release.</returns>
    internal EtcdCluster Cluster(string release) =>
        Started(release == EtcdImages.Release37 ? Cluster37 : Cluster35, release);

    private static EtcdCluster Started(EtcdCluster? cluster, string release)
    {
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
        var starts = new[]
        {
            StartAsync(image37, 1, authentication: true, cluster => Single37 = cluster),
            StartAsync(image37, ClusterMemberCount, authentication: false, cluster =>
                Cluster37 = cluster
            ),
            StartAsync(image35, 1, authentication: true, cluster => Single35 = cluster),
            StartAsync(image35, ClusterMemberCount, authentication: false, cluster =>
                Cluster35 = cluster
            ),
        };

        try
        {
            await Task.WhenAll(starts);
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    private static async Task StartAsync(
        string image,
        int memberCount,
        bool authentication,
        Action<EtcdCluster> assign
    )
    {
        var cluster = await EtcdCluster.StartAsync(
            image,
            memberCount,
            authentication,
            CancellationToken.None
        );
        assign(cluster);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Single37 is { } single37)
        {
            Single37 = null;
            await single37.DisposeAsync();
        }

        if (Cluster37 is { } cluster37)
        {
            Cluster37 = null;
            await cluster37.DisposeAsync();
        }

        if (Single35 is { } single35)
        {
            Single35 = null;
            await single35.DisposeAsync();
        }

        if (Cluster35 is { } cluster35)
        {
            Cluster35 = null;
            await cluster35.DisposeAsync();
        }
    }
}
