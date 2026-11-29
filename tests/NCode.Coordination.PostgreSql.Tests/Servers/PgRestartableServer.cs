// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Volumes;
using Npgsql;
using Testcontainers.PostgreSql;

namespace NCode.Coordination.PostgreSql.Tests.Servers;

/// <summary>
/// A PostgreSQL 19 server in Docker of one test's own, published on a host port reserved before it starts, so a stop
/// and a start keep its endpoint. Its data directory is on disk, on a volume of its own, so a stop and a start keep
/// its data, and so does a container that replaces one whose start failed.
/// </summary>
/// <param name="container">The container that runs the server.</param>
/// <param name="volume">The volume that holds the server's data directory.</param>
/// <param name="hostPort">The host port on which the container publishes the server's port.</param>
internal sealed class PgRestartableServer(IContainer container, IVolume volume, int hostPort)
    : IAsyncDisposable
{
    /// <summary>
    /// The port on which PostgreSQL listens inside its container, to which the host port is published.
    /// </summary>
    internal const ushort Port = 5432;

    /// <summary>
    /// The name of the superuser and of the database that the module creates.
    /// </summary>
    private const string UserName = "postgres";

    /// <summary>
    /// The password of the superuser, which the module sets.
    /// </summary>
    private const string Password = "postgres";

    /// <summary>
    /// Starts a server on a freshly reserved host port.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The started server.</returns>
    public static async ValueTask<PgRestartableServer> StartAsync(
        CancellationToken cancellationToken
    )
    {
        return await PgPorts.StartOnFreePortsAsync(1, StartOnPortAsync, cancellationToken);
    }

    /// <summary>
    /// Starts a server on a host port.
    /// </summary>
    /// <param name="ports">The reserved host ports, of which the first publishes the server.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The started server.</returns>
    private static async ValueTask<PgRestartableServer> StartOnPortAsync(
        IReadOnlyList<int> ports,
        CancellationToken cancellationToken
    )
    {
        var hostPort = ports[0];
        var volume = new VolumeBuilder().Build();
        IContainer? container = null;
        try
        {
            await volume.CreateAsync(cancellationToken);
            container = CreateContainer(hostPort, volume);
            await container.StartAsync(cancellationToken);
        }
        catch (Exception failure)
        {
            await DisposeAfterFailedStartAsync(container, volume, failure);
            throw;
        }

        return new PgRestartableServer(container, volume, hostPort);
    }

    /// <summary>
    /// Disposes what a failed start built, keeping the start's failure: a failed disposal is thrown together with it,
    /// never in its place.
    /// </summary>
    /// <param name="container">
    /// The container that the failed start built, or <see langword="null"/> when it built none.
    /// </param>
    /// <param name="volume">The volume that the failed start built.</param>
    /// <param name="failure">The failure of the start.</param>
    /// <returns>A task that completes when both have been disposed.</returns>
    private static async ValueTask DisposeAfterFailedStartAsync(
        IContainer? container,
        IVolume volume,
        Exception failure
    )
    {
        List<Exception> cleanupFailures = [];

        if (container is not null)
        {
            try
            {
                await container.DisposeAsync();
            }
            catch (Exception exception)
            {
                cleanupFailures.Add(exception);
            }
        }

        try
        {
            await volume.DisposeAsync();
        }
        catch (Exception exception)
        {
            cleanupFailures.Add(exception);
        }

        if (cleanupFailures.Count > 0)
        {
            throw new AggregateException([failure, .. cleanupFailures]);
        }
    }

    /// <summary>
    /// Creates the server's container on a host port, with its data directory on a volume that outlives the container.
    /// </summary>
    /// <param name="hostPort">The host port on which the container publishes the server's port.</param>
    /// <param name="volume">The volume that holds the server's data directory.</param>
    /// <returns>The container, not yet started.</returns>
    private static IContainer CreateContainer(int hostPort, IVolume volume)
    {
        return new PostgreSqlBuilder(PgServers.Image19)
            .WithCommand([.. PgServers.DurableCommand])
            .WithPortBinding(hostPort, Port)
            .WithVolumeMount(volume, PgServers.DataPath19)
            .Build();
    }

    /// <summary>
    /// Gets or sets the container that runs the server, which a stop and a start keep, and which a failed start again
    /// replaces.
    /// </summary>
    private IContainer Container { get; set; } = container;

    /// <summary>
    /// Gets the source of <see cref="ContainerReplaced"/>.
    /// </summary>
    private TaskCompletionSource Replaced { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Gets a task that completes when a start again first replaces the server's container, after a start that failed.
    /// </summary>
    public Task ContainerReplaced => Replaced.Task;

    /// <summary>
    /// Gets the volume that holds the server's data directory, which a replacing container mounts again.
    /// </summary>
    private IVolume Volume { get; } = volume;

    /// <summary>
    /// Gets or sets a value indicating whether the container's last start failed, so the next start replaces it.
    /// </summary>
    private bool LastStartFailed { get; set; }

    /// <summary>
    /// Gets the host port on which the container publishes the server, reserved before the first start so that every
    /// start uses it.
    /// </summary>
    private int HostPort { get; } = hostPort;

    /// <summary>
    /// Gets the connection string of the server as <c>postgres</c>, which a stop and a start keep, and which rechecks
    /// a host every second.
    /// </summary>
    public string ConnectionString =>
        new NpgsqlConnectionStringBuilder
        {
            Host = Container.Hostname,
            Port = HostPort,
            Username = UserName,
            Password = Password,
            Database = UserName,
            HostRecheckSeconds = 1,
        }.ConnectionString;

    /// <summary>
    /// Stops the server.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the stop.</param>
    /// <returns>A task that completes when the server has stopped.</returns>
    public async ValueTask StopAsync(CancellationToken cancellationToken) =>
        await Container.StopAsync(cancellationToken);

    /// <summary>
    /// Starts the server's container, replacing it first when its last start failed: Docker never publishes the port
    /// of a container whose start it refused, on any later start.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>A task that completes when the server accepts connections.</returns>
    private async ValueTask StartOnceAsync(CancellationToken cancellationToken)
    {
        if (LastStartFailed)
        {
            Replaced.TrySetResult();
            await Container.DisposeAsync();
            Container = CreateContainer(HostPort, Volume);
        }

        LastStartFailed = true;
        await Container.StartAsync(cancellationToken);
        LastStartFailed = false;
    }

    /// <summary>
    /// Starts the stopped server again on the same endpoint with the same data, trying again while another process
    /// holds its host port, until <see cref="PgPorts.StartLimit"/> has passed.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>A task that completes when the server accepts connections.</returns>
    public async ValueTask StartAgainAsync(CancellationToken cancellationToken) =>
        await PgPorts.StartAgainAsync(StartOnceAsync, cancellationToken);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        try
        {
            await Container.DisposeAsync();
        }
        finally
        {
            await Volume.DisposeAsync();
        }
    }
}
