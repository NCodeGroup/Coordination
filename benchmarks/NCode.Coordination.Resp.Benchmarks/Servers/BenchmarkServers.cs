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

    private ImmutableArray<IContainer> Containers { get; }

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

        return new BenchmarkServers(servers.ToImmutable(), containers.ToImmutable());
    }

    private static bool IsSelected(BenchmarkOptions options, string name) =>
        options.Servers.IsEmpty || options.Servers.Contains(name);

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

    private static string GetEndpoint(IContainer container) =>
        $"{container.Hostname}:{container.GetMappedPublicPort(Port)}";

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        foreach (var container in Containers)
        {
            await container.DisposeAsync();
        }
    }
}
