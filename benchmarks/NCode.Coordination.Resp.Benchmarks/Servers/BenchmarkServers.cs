// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using NCode.Coordination.Resp.Tests.Servers;

namespace NCode.Coordination.Resp.Benchmarks.Servers;

/// <summary>
/// The Valkey and Garnet servers that a run of the benchmark uses, each either given by its endpoint or started in
/// Docker, and the containers that this instance started.
/// </summary>
internal sealed class BenchmarkServers : IAsyncDisposable
{
    /// <summary>
    /// The line that a Valkey or Garnet server logs when it accepts connections, which the container's wait strategy
    /// watches for.
    /// </summary>
    private const string ReadyMessage = "Ready to accept connections";

    /// <summary>
    /// The port that a Valkey or Garnet server listens on inside its container.
    /// </summary>
    private const ushort Port = 6379;

    /// <summary>
    /// Resolves the servers the options select, starting a container in Docker for each one that has no endpoint.
    /// </summary>
    /// <param name="options">The options that select the servers and their endpoints.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The servers to run against and the containers that were started for them.</returns>
    public static async ValueTask<BenchmarkServers> StartAsync(
        BenchmarkOptions options,
        CancellationToken cancellationToken
    )
    {
        var servers = ImmutableArray.CreateBuilder<BenchmarkServer>();
        var containers = ImmutableArray.CreateBuilder<IContainer>();
        try
        {
            if (IsSelected(options, BenchmarkOptions.ValkeyServer))
            {
                var endpoint = options.ValkeyEndpoint;
                if (endpoint is null)
                {
                    var container = CreateContainer(RespImages.Valkey);
                    containers.Add(container);
                    await container.StartAsync(cancellationToken);
                    endpoint = GetEndpoint(container);
                }

                servers.Add(
                    new BenchmarkServer(
                        BenchmarkOptions.ValkeyServer,
                        endpoint,
                        RespProfiles.Valkey
                    )
                );
            }

            if (IsSelected(options, BenchmarkOptions.GarnetServer))
            {
                var endpoint = options.GarnetEndpoint;
                if (endpoint is null)
                {
                    var container = CreateContainer(RespImages.Garnet, RespImages.GarnetCommand);
                    containers.Add(container);
                    await container.StartAsync(cancellationToken);
                    endpoint = GetEndpoint(container);
                }

                servers.Add(
                    new BenchmarkServer(
                        BenchmarkOptions.GarnetServer,
                        endpoint,
                        RespProfiles.Garnet
                    )
                );
            }
        }
        catch
        {
            foreach (var container in containers)
            {
                await container.DisposeAsync();
            }

            throw;
        }

        var started = servers.ToImmutable();
        var owned = containers.ToImmutable();
        return new BenchmarkServers(started, owned);
    }

    /// <summary>
    /// Determines whether a run uses a server, which it does when the options select no server or name this one.
    /// </summary>
    /// <param name="options">The options that select the servers.</param>
    /// <param name="name">The name of the server.</param>
    /// <returns><see langword="true"/> when the run uses the server; otherwise, <see langword="false"/>.</returns>
    private static bool IsSelected(BenchmarkOptions options, string name) =>
        options.Servers.IsEmpty || options.Servers.Contains(name);

    /// <summary>
    /// Builds a container that runs a server's image, publishes its port to a random host port and waits until the server
    /// accepts connections.
    /// </summary>
    /// <param name="image">The image of the server.</param>
    /// <param name="command">The arguments to start the server with, or <see langword="null"/> for the image's own.</param>
    /// <returns>The container, which is not started.</returns>
    private static IContainer CreateContainer(string image, IReadOnlyList<string>? command = null)
    {
        var waitStrategy = Wait.ForUnixContainer().UntilMessageIsLogged(ReadyMessage);
        var builder = new ContainerBuilder(image)
            .WithPortBinding(Port, true)
            .WithWaitStrategy(waitStrategy);

        if (command is not null)
        {
            builder = builder.WithCommand([.. command]);
        }

        return builder.Build();
    }

    /// <summary>
    /// Gets the endpoint that reaches a started container's server from the host.
    /// </summary>
    /// <param name="container">The started container.</param>
    /// <returns>The host name and the mapped port of the container, as <c>host:port</c>.</returns>
    private static string GetEndpoint(IContainer container)
    {
        var port = container.GetMappedPublicPort(Port);
        return $"{container.Hostname}:{port}";
    }

    /// <summary>
    /// Initializes the servers a run uses and the containers that were started for them.
    /// </summary>
    /// <param name="servers">The servers to run against, Valkey before Garnet.</param>
    /// <param name="containers">The containers that were started, which <see cref="DisposeAsync"/> disposes.</param>
    private BenchmarkServers(
        ImmutableArray<BenchmarkServer> servers,
        ImmutableArray<IContainer> containers
    )
    {
        Servers = servers;
        Containers = containers;
    }

    /// <summary>
    /// Gets the servers to run against, Valkey before Garnet.
    /// </summary>
    public ImmutableArray<BenchmarkServer> Servers { get; }

    /// <summary>
    /// Gets the containers that this instance started, which it disposes.
    /// </summary>
    private ImmutableArray<IContainer> Containers { get; }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        foreach (var container in Containers)
        {
            await container.DisposeAsync();
        }
    }
}
