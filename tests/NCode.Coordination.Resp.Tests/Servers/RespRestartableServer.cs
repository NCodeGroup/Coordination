// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace NCode.Coordination.Resp.Tests.Servers;

/// <summary>
/// A RESP server in Docker of one test's own, published on a host port reserved before it starts, so a stop and a start
/// keep its endpoint.
/// </summary>
/// <param name="container">The container that runs the server.</param>
/// <param name="createContainer">The factory of a container that replaces one whose start failed.</param>
/// <param name="hostPort">The host port on which the container publishes the server's port.</param>
internal sealed class RespRestartableServer(
    IContainer container,
    Func<IContainer> createContainer,
    int hostPort
) : IAsyncDisposable
{
    /// <summary>
    /// The port on which a RESP server listens inside its container, to which the host port is published.
    /// </summary>
    internal const ushort Port = 6379;

    /// <summary>
    /// Starts a server from an image.
    /// </summary>
    /// <param name="image">The image to run.</param>
    /// <param name="command">The arguments of the server's command, empty to run the image's default.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The started server.</returns>
    public static async ValueTask<RespRestartableServer> StartAsync(
        string image,
        IReadOnlyList<string> command,
        CancellationToken cancellationToken
    )
    {
        return await RespPorts.StartOnFreePortsAsync(
            1,
            (ports, token) => StartOnPortAsync(image, command, ports[0], token),
            cancellationToken
        );
    }

    /// <summary>
    /// Starts a server from an image on a host port.
    /// </summary>
    /// <param name="image">The image to run.</param>
    /// <param name="command">The arguments of the server's command, empty to run the image's default.</param>
    /// <param name="hostPort">The host port on which the container publishes the server's port.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The started server.</returns>
    private static async ValueTask<RespRestartableServer> StartOnPortAsync(
        string image,
        IReadOnlyList<string> command,
        int hostPort,
        CancellationToken cancellationToken
    )
    {
        IContainer Create() => CreateContainer(image, command, hostPort);

        var container = Create();
        try
        {
            await container.StartAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            await RespDisposal.DisposeEachAsync([container], exception, TimeProvider.System);
            throw;
        }

        return new RespRestartableServer(container, Create, hostPort);
    }

    /// <summary>
    /// Creates a server's container from an image on a host port.
    /// </summary>
    /// <param name="image">The image to run.</param>
    /// <param name="command">The arguments of the server's command, empty to run the image's default.</param>
    /// <param name="hostPort">The host port on which the container publishes the server's port.</param>
    /// <returns>The container, not yet started.</returns>
    private static IContainer CreateContainer(
        string image,
        IReadOnlyList<string> command,
        int hostPort
    )
    {
        var waitStrategy = Wait.ForUnixContainer().UntilMessageIsLogged(RespServers.ReadyMessage);
        var builder = new ContainerBuilder(image)
            .WithPortBinding(hostPort, Port)
            .WithWaitStrategy(waitStrategy);

        if (command.Count > 0)
        {
            builder = builder.WithCommand([.. command]);
        }

        return builder.Build();
    }

    /// <summary>
    /// Gets or sets the container that runs the server, which a stop and a start keep, and which a failed start again
    /// replaces.
    /// </summary>
    private IContainer Container { get; set; } = container;

    /// <summary>
    /// Gets the factory of a container that replaces one whose start failed.
    /// </summary>
    private Func<IContainer> CreateReplacement { get; } = createContainer;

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
    /// Gets or sets a value indicating whether the container's last start failed, so the next start replaces it.
    /// </summary>
    private bool LastStartFailed { get; set; }

    /// <summary>
    /// Gets the host port on which the container publishes the server, reserved before the first start so that every
    /// start uses it.
    /// </summary>
    private int HostPort { get; } = hostPort;

    /// <summary>
    /// Gets the <c>host:port</c> of the server, which a stop and a start keep.
    /// </summary>
    public string Endpoint => $"{Container.Hostname}:{HostPort}";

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
            await RespDisposal.DisposeEachAsync([Container], null, TimeProvider.System);
            Container = CreateReplacement();
        }

        LastStartFailed = true;
        await Container.StartAsync(cancellationToken);
        LastStartFailed = false;
    }

    /// <summary>
    /// Starts the stopped server again on the same endpoint, trying again while another process holds its host
    /// port, until <see cref="RespPorts.StartLimit"/> has passed; a container that replaces one whose start failed
    /// starts without the stopped server's data.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>A task that completes when the server accepts connections.</returns>
    public async ValueTask StartAgainAsync(CancellationToken cancellationToken) =>
        await RespPorts.StartAgainAsync(StartOnceAsync, cancellationToken);

    /// <inheritdoc />
    public ValueTask DisposeAsync() =>
        RespDisposal.DisposeEachAsync([Container], null, TimeProvider.System);
}
