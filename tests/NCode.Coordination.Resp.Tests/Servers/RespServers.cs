// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

[assembly: AssemblyFixture(typeof(NCode.Coordination.Resp.Tests.Servers.RespServers))]

namespace NCode.Coordination.Resp.Tests.Servers;

/// <summary>
/// Starts one Valkey server, two Garnet servers, a three-node Valkey cluster and a three-node Garnet cluster in Docker
/// for the whole test run, when <see cref="EnvironmentVariable"/> is <c>docker</c>.
/// </summary>
public sealed class RespServers : IAsyncLifetime
{
    /// <summary>The environment variable that turns the server tests on when its value is <c>docker</c>.</summary>
    public const string EnvironmentVariable = "NCODE_COORDINATION_RESP_SERVERS";

    /// <summary>The Valkey image the tests run against, pinned by its tag and the digest of its multi-architecture index.</summary>
    public const string ValkeyImage = RespImages.Valkey;

    /// <summary>The Garnet image the tests run against, pinned by its tag and the digest of its multi-architecture index.</summary>
    public const string GarnetImage = RespImages.Garnet;

    /// <summary>
    /// The line that a Valkey or Garnet server logs when it accepts connections, which the container's wait strategy
    /// watches for.
    /// </summary>
    internal const string ReadyMessage = "Ready to accept connections";

    /// <summary>
    /// The line that the cluster script prints once every node is up and the cluster state is ok, which the cluster
    /// container's wait strategy watches for.
    /// </summary>
    private const string ClusterReadyMessage = "Cluster ready";

    /// <summary>
    /// The number of nodes of each cluster the tests start.
    /// </summary>
    private const int ClusterNodes = 3;

    /// <summary>
    /// The port just below the Valkey cluster's bus ports: the script gives node <c>i</c>, counted from 1, the bus port
    /// this plus <c>i</c>, so they stay below 65,536 whatever host ports the nodes get.
    /// </summary>
    private const int ClusterBusPortBase = 16379;

    private const ushort Port = 6379;

    /// <summary>Gets a value indicating whether the server tests run.</summary>
    public static bool Enabled =>
        Environment.GetEnvironmentVariable(EnvironmentVariable) == "docker";

    /// <summary>
    /// Gets the arguments that start Garnet with Lua scripting and Lua in transactions turned on, which the provider
    /// needs.
    /// </summary>
    internal static IReadOnlyList<string> GarnetCommand => RespImages.GarnetCommand;

    private static IContainer CreateContainer(string image, params IEnumerable<string> command)
    {
        string[] arguments = [.. command];
        var waitStrategy = Wait.ForUnixContainer().UntilMessageIsLogged(ReadyMessage);
        var builder = new ContainerBuilder(image)
            .WithPortBinding(Port, true)
            .WithWaitStrategy(waitStrategy);

        if (arguments.Length > 0)
        {
            builder = builder.WithCommand(arguments);
        }

        return builder.Build();
    }

    private static string GetEndpoint(IContainer container) =>
        $"{container.Hostname}:{container.GetMappedPublicPort(Port)}";

    /// <summary>
    /// Builds the shell script that starts one Valkey node per port, creates a cluster of them with no replicas, and
    /// prints the ready message once the cluster state is ok.
    /// </summary>
    /// <param name="ports">The host ports of the nodes, each published as itself.</param>
    /// <returns>The script that the cluster container runs.</returns>
    private static string ClusterScript(IReadOnlyList<int> ports)
    {
        var list = string.Join(" ", ports);
        var addresses = GetClusterAddresses(ports);
        var nodes = string.Join(" ", addresses);
        return "i=0; "
            + $"for p in {list}; do i=$((i+1)); "
            + $"valkey-server --port $p --cluster-enabled yes --cluster-port $(({ClusterBusPortBase}+i)) "
            + $"--cluster-config-file nodes-$p.conf --cluster-announce-ip {RespNodes.Host} "
            + "--save '' --appendonly no --daemonize yes --logfile /data/$p.log; done; "
            + $"for p in {list}; do until valkey-cli -p $p ping >/dev/null 2>&1; do sleep 0.1; done; done; "
            + $"valkey-cli --cluster create {nodes} --cluster-replicas 0 --cluster-yes; "
            + $"for p in {list}; do until valkey-cli -p $p cluster info | grep -q {RespNodes.ClusterStateOk}; do sleep 0.1; done; done; "
            + $"echo '{ClusterReadyMessage}'; exec sleep infinity";
    }

    /// <summary>
    /// Gets the <c>host:port</c> of each node of the cluster.
    /// </summary>
    /// <param name="ports">The host ports of the nodes.</param>
    /// <returns>The address of each node, in the order of the ports.</returns>
    private static IReadOnlyList<string> GetClusterAddresses(IReadOnlyList<int> ports)
    {
        var addresses = ports.Select(port => $"{RespNodes.Host}:{port}");

        return [.. addresses];
    }

    /// <summary>
    /// Starts the three-node Valkey cluster in one container, each node on a host port published as itself.
    /// </summary>
    /// <param name="ports">The host ports of the nodes.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The started container and the ports its nodes listen on.</returns>
    private static async ValueTask<(
        IContainer Container,
        IReadOnlyList<int> Ports
    )> StartValkeyClusterAsync(IReadOnlyList<int> ports, CancellationToken cancellationToken)
    {
        var script = ClusterScript(ports);
        var waitStrategy = Wait.ForUnixContainer().UntilMessageIsLogged(ClusterReadyMessage);
        var builder = new ContainerBuilder(ValkeyImage)
            .WithEntrypoint("sh", "-c")
            .WithCommand(script)
            .WithWaitStrategy(waitStrategy);
        foreach (var port in ports)
        {
            builder = builder.WithPortBinding(port, port);
        }

        var container = builder.Build();
        try
        {
            await container.StartAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            await RespDisposal.DisposeEachAsync([container], exception, TimeProvider.System);
            throw;
        }

        return (container, ports);
    }

    /// <summary>
    /// Starts the three-node Garnet cluster in one container and joins the nodes into a cluster.
    /// </summary>
    /// <param name="ports">The host ports of the nodes.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The started container and the ports its nodes listen on.</returns>
    private static async ValueTask<(
        IContainer Container,
        IReadOnlyList<int> Ports
    )> StartGarnetClusterAsync(IReadOnlyList<int> ports, CancellationToken cancellationToken)
    {
        var container = RespGarnetCluster.CreateContainer(ports, []);
        try
        {
            await container.StartAsync(cancellationToken);
            await RespGarnetCluster.JoinAsync(ports, ClusterNodes, cancellationToken);
        }
        catch (Exception exception)
        {
            await RespDisposal.DisposeEachAsync([container], exception, TimeProvider.System);
            throw;
        }

        return (container, ports);
    }

    /// <summary>Gets the <c>host:port</c> of the Valkey server, empty until it is started.</summary>
    public string Valkey { get; private set; } = "";

    /// <summary>Gets the <c>host:port</c> of the Garnet server with Lua enabled, empty until it is started.</summary>
    public string Garnet { get; private set; } = "";

    /// <summary>Gets the <c>host:port</c> of the Garnet server with Lua disabled, empty until it is started.</summary>
    public string GarnetWithoutLua { get; private set; } = "";

    /// <summary>
    /// Gets the <c>host:port</c> list of the Valkey cluster's three nodes, empty until it is started.
    /// </summary>
    public string ValkeyCluster { get; private set; } = "";

    /// <summary>
    /// Gets the <c>host:port</c> list of the Garnet cluster's three nodes, empty until it is started.
    /// </summary>
    public string GarnetCluster { get; private set; } = "";

    private IContainer? ValkeyContainer { get; set; }

    /// <summary>
    /// Gets the container that runs the three nodes of the Valkey cluster, so that disposing it stops them all.
    /// </summary>
    private IContainer? ValkeyClusterContainer { get; set; }

    /// <summary>
    /// Gets the container that runs the three nodes of the Garnet cluster, so that disposing it stops them all.
    /// </summary>
    private IContainer? GarnetClusterContainer { get; set; }

    private IContainer? GarnetContainer { get; set; }

    private IContainer? GarnetWithoutLuaContainer { get; set; }

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        if (!Enabled)
        {
            return;
        }

        var valkey = CreateContainer(ValkeyImage);
        var garnet = CreateContainer(GarnetImage, GarnetCommand);
        var garnetWithoutLua = CreateContainer(GarnetImage);

        ValkeyContainer = valkey;
        GarnetContainer = garnet;
        GarnetWithoutLuaContainer = garnetWithoutLua;

        var startValkey = valkey.StartAsync(CancellationToken.None);
        var startGarnet = garnet.StartAsync(CancellationToken.None);
        var startGarnetWithoutLua = garnetWithoutLua.StartAsync(CancellationToken.None);
        var startValkeyCluster = RespPorts
            .StartOnFreePortsAsync(ClusterNodes, StartValkeyClusterAsync, CancellationToken.None)
            .AsTask();
        var startGarnetCluster = RespPorts
            .StartOnFreePortsAsync(ClusterNodes, StartGarnetClusterAsync, CancellationToken.None)
            .AsTask();
        try
        {
            await Task.WhenAll(
                startValkey,
                startGarnet,
                startGarnetWithoutLua,
                startValkeyCluster,
                startGarnetCluster
            );
        }
        catch (Exception exception)
        {
            if (startValkeyCluster.IsCompletedSuccessfully)
            {
                var startedValkeyCluster = await startValkeyCluster;
                ValkeyClusterContainer = startedValkeyCluster.Container;
            }

            if (startGarnetCluster.IsCompletedSuccessfully)
            {
                var startedGarnetCluster = await startGarnetCluster;
                GarnetClusterContainer = startedGarnetCluster.Container;
            }

            await DisposeContainersAsync(exception);
            throw;
        }

        var valkeyCluster = await startValkeyCluster;
        var garnetCluster = await startGarnetCluster;
        ValkeyClusterContainer = valkeyCluster.Container;
        GarnetClusterContainer = garnetCluster.Container;

        Valkey = GetEndpoint(valkey);
        Garnet = GetEndpoint(garnet);
        GarnetWithoutLua = GetEndpoint(garnetWithoutLua);
        var addresses = GetClusterAddresses(valkeyCluster.Ports);
        ValkeyCluster = string.Join(",", addresses);
        GarnetCluster = RespGarnetCluster.GetEndpoint(garnetCluster.Ports);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => DisposeContainersAsync(null);

    /// <summary>
    /// Disposes each container that the start created, each one even when another fails to dispose or runs out of
    /// time.
    /// </summary>
    /// <param name="failure">The failure of the start that the disposal follows, or null when there is none.</param>
    /// <returns>A task that completes when each created container is disposed.</returns>
    private async ValueTask DisposeContainersAsync(Exception? failure)
    {
        IContainer?[] containers =
        [
            ValkeyContainer,
            GarnetContainer,
            GarnetWithoutLuaContainer,
            ValkeyClusterContainer,
            GarnetClusterContainer,
        ];
        ValkeyContainer = null;
        GarnetContainer = null;
        GarnetWithoutLuaContainer = null;
        ValkeyClusterContainer = null;
        GarnetClusterContainer = null;
        var created = containers.OfType<IContainer>();

        await RespDisposal.DisposeEachAsync(created, failure, TimeProvider.System);
    }
}
