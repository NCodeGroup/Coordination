// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using NCode.Coordination.Benchmarks;
using NCode.Coordination.Resp.Tests.Servers;

namespace NCode.Coordination.Resp.Benchmarks;

/// <summary>
/// The RESP provider's benchmark: the harness's workloads against Valkey and Garnet, each started in Docker unless its
/// endpoint is given.
/// </summary>
internal static class RespBenchmark
{
    /// <summary>
    /// The name of the endpoint flag's value in the help of each server.
    /// </summary>
    private const string EndpointValue = "host:port";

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
    /// Gets the benchmark's description for the harness: its project, its servers and its workloads.
    /// </summary>
    public static BenchmarkProvider Provider { get; } =
        new(
            "benchmarks/NCode.Coordination.Resp.Benchmarks",
            "Runs each workload against Valkey, then Garnet, each started in Docker unless its endpoint is given.",
            [
                new BenchmarkServerDefinition(
                    "valkey",
                    EndpointValue,
                    "a running Valkey to use instead of starting one",
                    (endpoint, cancellationToken) =>
                        StartAsync(
                            endpoint,
                            RespProfiles.Valkey,
                            RespImages.Valkey,
                            null,
                            cancellationToken
                        )
                ),
                new BenchmarkServerDefinition(
                    "garnet",
                    EndpointValue,
                    "a running Garnet to use instead of starting one (started with --lua --lua-transaction-mode)",
                    (endpoint, cancellationToken) =>
                        StartAsync(
                            endpoint,
                            RespProfiles.Garnet,
                            RespImages.Garnet,
                            RespImages.GarnetCommand,
                            cancellationToken
                        )
                ),
            ],
            [
                BenchmarkWorkloadNames.Occurrence,
                BenchmarkWorkloadNames.RecordSwap,
                BenchmarkWorkloadNames.RecordSwapSpread,
                BenchmarkWorkloadNames.Counter,
                BenchmarkWorkloadNames.Lease,
                BenchmarkWorkloadNames.Notification,
                BenchmarkWorkloadNames.RecordWatch,
            ]
        );

    /// <summary>
    /// Connects to the running server at the endpoint given, or starts a container that runs the server's image and
    /// waits until the server accepts connections.
    /// </summary>
    /// <param name="endpoint">The <c>host:port</c> of a running server, or <see langword="null"/> to start one.</param>
    /// <param name="profile">The provider profile that matches the server.</param>
    /// <param name="image">The image of the server.</param>
    /// <param name="command">The arguments to start the server with, or <see langword="null"/> for the image's own.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The server, whose resource is the container this method started, if any.</returns>
    private static async ValueTask<BenchmarkServer> StartAsync(
        string? endpoint,
        RespProfile profile,
        string image,
        IReadOnlyList<string>? command,
        CancellationToken cancellationToken
    )
    {
        if (endpoint is not null)
        {
            return CreateServer(endpoint, profile, null);
        }

        var container = CreateContainer(image, command);
        try
        {
            await container.StartAsync(cancellationToken);
            var address = GetEndpoint(container);
            return CreateServer(address, profile, container);
        }
        catch
        {
            await container.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// Describes a server for the harness: the provider registered against the endpoint and bound.
    /// </summary>
    /// <param name="endpoint">The <c>host:port</c> the server listens on.</param>
    /// <param name="profile">The provider profile that matches the server.</param>
    /// <param name="resource">What the run disposes once it ends, or <see langword="null"/> for a running server.</param>
    /// <returns>The server.</returns>
    private static BenchmarkServer CreateServer(
        string endpoint,
        RespProfile profile,
        IAsyncDisposable? resource
    ) =>
        new(
            coordination =>
                coordination
                    .AddRespProvider(resp =>
                    {
                        resp.Configuration = endpoint;
                        resp.Profile = profile;
                    })
                    .Bind(new ProviderBinding(RespCoordinationBuilderExtensions.ProviderName)),
            resource
        );

    /// <summary>
    /// Builds a container that runs a server's image, publishes its port to a random host port and waits until the server
    /// accepts connections.
    /// </summary>
    /// <param name="image">The image of the server.</param>
    /// <param name="command">The arguments to start the server with, or <see langword="null"/> for the image's own.</param>
    /// <returns>The container, which is not started.</returns>
    private static IContainer CreateContainer(string image, IReadOnlyList<string>? command)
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
}
