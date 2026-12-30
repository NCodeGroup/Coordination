// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace NCode.Coordination.Resp.Tests.Servers;

/// <summary>
/// A Valkey primary, its replica and three Sentinels that monitor them, in one container of one test's own, each on a
/// host port reserved before it starts and published as itself, so the addresses the Sentinels announce reach the
/// test host.
/// </summary>
/// <param name="container">The container that runs the servers and the Sentinels.</param>
/// <param name="ports">The host ports of the primary, the replica and each Sentinel, in that order.</param>
internal sealed class RespValkeySentinelServer(IContainer container, IReadOnlyList<int> ports)
    : IAsyncDisposable
{
    /// <summary>
    /// The name under which the Sentinels monitor the primary, which the configuration string names.
    /// </summary>
    private const string ServiceName = "coordination";

    /// <summary>
    /// How long, in milliseconds, a Sentinel waits for the primary to answer before it holds it down.
    /// </summary>
    private const int DownAfterMilliseconds = 1000;

    /// <summary>
    /// How long, in milliseconds, the Sentinels give a failover before they try another.
    /// </summary>
    private const int FailoverTimeoutMilliseconds = 10000;

    /// <summary>
    /// The number of Sentinels that monitor the primary.
    /// </summary>
    private const int SentinelCount = 3;

    /// <summary>
    /// The number of Sentinels that must agree that the primary is down before one of them fails it over.
    /// </summary>
    private const int Quorum = 2;

    /// <summary>
    /// The number of host ports the servers and the Sentinels take: the primary's, the replica's and each Sentinel's.
    /// </summary>
    private const int PortCount = 2 + SentinelCount;

    /// <summary>
    /// The position of the first Sentinel's port in the list of ports.
    /// </summary>
    private const int FirstSentinel = 2;

    /// <summary>
    /// The line that the container's script prints once every Sentinel sees the replica and the other Sentinels,
    /// which the container's wait strategy watches for.
    /// </summary>
    private const string SentinelsReadyMessage = "Sentinels ready";

    /// <summary>
    /// The signal that kills the primary's process at once, as a crash does.
    /// </summary>
    private const string StopSignal = "KILL";

    /// <summary>
    /// Starts a Valkey primary, a replica of it and three Sentinels that monitor the primary, none of which persists
    /// anything.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The started servers.</returns>
    public static async ValueTask<RespValkeySentinelServer> StartAsync(
        CancellationToken cancellationToken
    )
    {
        return await RespPorts.StartOnFreePortsAsync(
            PortCount,
            StartOnPortsAsync,
            cancellationToken
        );
    }

    /// <summary>
    /// Starts a Valkey primary, a replica of it and three Sentinels on the given host ports.
    /// </summary>
    /// <param name="ports">The host ports of the primary, the replica and each Sentinel, in that order.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The started servers.</returns>
    private static async ValueTask<RespValkeySentinelServer> StartOnPortsAsync(
        IReadOnlyList<int> ports,
        CancellationToken cancellationToken
    )
    {
        var script = Script(ports);
        var waitStrategy = Wait.ForUnixContainer().UntilMessageIsLogged(SentinelsReadyMessage);
        var builder = new ContainerBuilder(RespServers.ValkeyImage)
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

        return new RespValkeySentinelServer(container, ports);
    }

    /// <summary>
    /// Builds the shell script that starts the primary, a replica of it and the Sentinels in the background, each
    /// Sentinel from a configuration file of its own that it can rewrite, and prints the ready message once every
    /// Sentinel sees the replica and the other Sentinels.
    /// </summary>
    /// <param name="ports">The host ports of the primary, the replica and each Sentinel, in that order.</param>
    /// <returns>The script that the container runs.</returns>
    private static string Script(IReadOnlyList<int> ports)
    {
        const string options =
            "--save '' --appendonly no --repl-diskless-sync-delay 0 --daemonize yes";
        var primaryPort = ports[0];
        var replicaPort = ports[1];
        var primaryPidFile = PidFile(primaryPort);
        List<string> commands =
        [
            $"valkey-server --port {primaryPort} {options} --pidfile {primaryPidFile} --logfile /data/{primaryPort}.log",
            $"valkey-server --port {replicaPort} --replicaof {RespNodes.Host} {primaryPort} {options} --logfile /data/{replicaPort}.log",
        ];
        for (var index = FirstSentinel; index < ports.Count; index++)
        {
            var port = ports[index];
            commands.Add(
                $"printf '%s\\n' 'port {port}' 'sentinel announce-ip {RespNodes.Host}' 'sentinel announce-port {port}' "
                    + $"'sentinel monitor {ServiceName} {RespNodes.Host} {primaryPort} {Quorum}' "
                    + $"'sentinel down-after-milliseconds {ServiceName} {DownAfterMilliseconds}' "
                    + $"'sentinel failover-timeout {ServiceName} {FailoverTimeoutMilliseconds}' > /data/{port}.conf"
            );
            commands.Add(
                $"valkey-sentinel /data/{port}.conf --daemonize yes --logfile /data/{port}.log"
            );
        }

        for (var index = FirstSentinel; index < ports.Count; index++)
        {
            commands.Add(
                $"until valkey-cli -p {ports[index]} info sentinel 2>/dev/null | grep -q 'slaves=1,sentinels={SentinelCount}'; do sleep 0.1; done"
            );
        }

        commands.Add($"echo '{SentinelsReadyMessage}'");
        commands.Add("exec sleep infinity");
        return string.Join("; ", commands);
    }

    /// <summary>
    /// Returns the path in the container of the file that holds a server's process ID.
    /// </summary>
    /// <param name="port">The host port of the server.</param>
    /// <returns>The path of the file.</returns>
    private static string PidFile(int port) => $"/data/{port}.pid";

    /// <summary>
    /// Gets the container that runs the servers and the Sentinels.
    /// </summary>
    private IContainer Container { get; } = container;

    /// <summary>
    /// Gets the host ports of the primary, the replica and each Sentinel, in that order.
    /// </summary>
    private IReadOnlyList<int> Ports { get; } = ports;

    /// <summary>
    /// Gets the host port of the primary.
    /// </summary>
    private int PrimaryPort => Ports[0];

    /// <summary>
    /// Gets the host port of the replica.
    /// </summary>
    private int ReplicaPort => Ports[1];

    /// <summary>
    /// Gets the configuration string that finds the primary through the Sentinels: their <c>host:port</c> list and
    /// the service name.
    /// </summary>
    public string Endpoint
    {
        get
        {
            List<string> parts = [];
            for (var index = FirstSentinel; index < Ports.Count; index++)
            {
                parts.Add($"{RespNodes.Host}:{Ports[index]}");
            }

            parts.Add($"serviceName={ServiceName}");
            return string.Join(",", parts);
        }
    }

    /// <summary>
    /// Gets the <c>host:port</c> of the first Sentinel alone, without the service name.
    /// </summary>
    public string SentinelEndpoint => $"{RespNodes.Host}:{Ports[FirstSentinel]}";

    /// <summary>
    /// Waits until the replica has every write of the primary, so the writes made so far survive the failover.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>A task that completes when the replica has caught up.</returns>
    public async ValueTask WaitForReplicaAsync(CancellationToken cancellationToken)
    {
        var endpoint = $"{RespNodes.Host}:{PrimaryPort},{RespNodes.Host}:{ReplicaPort}";
        await using var admin = await RespNodes.ConnectAdminAsync(endpoint, cancellationToken);
        var primary = admin.GetServer(RespNodes.Host, PrimaryPort);
        var replica = admin.GetServer(RespNodes.Host, ReplicaPort);
        await RespNodes.WaitForReplicaAsync(primary, replica, cancellationToken);
    }

    /// <summary>
    /// Kills the primary's process, which closes its connections, so the Sentinels fail it over.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the kill.</param>
    /// <returns>A task that completes when the primary's process is gone.</returns>
    /// <exception cref="InvalidOperationException">The primary's process could not be killed.</exception>
    public async ValueTask StopPrimaryAsync(CancellationToken cancellationToken)
    {
        var command = $"kill -{StopSignal} $(cat {PidFile(PrimaryPort)})";
        var result = await Container.ExecAsync(["sh", "-c", command], cancellationToken);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"The primary's process could not be killed: {result.Stderr}"
            );
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() =>
        RespDisposal.DisposeEachAsync([Container], null, TimeProvider.System);
}
