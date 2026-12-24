// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using NCode.Coordination.Benchmarks;
using NCode.Coordination.Consul.Tests.Servers;

namespace NCode.Coordination.Consul.Benchmarks;

/// <summary>
/// The Consul provider's benchmark: the harness's workloads against Consul 2.1 and Consul 2.0, each a single server
/// started in Docker unless its address is given.
/// </summary>
internal static class ConsulBenchmark
{
    /// <summary>
    /// The name of the address flag's value in the help of each server.
    /// </summary>
    private const string EndpointValue = "url";

    /// <summary>
    /// The port that a Consul server serves its HTTP API on inside its container.
    /// </summary>
    private const ushort HttpPort = 8500;

    /// <summary>
    /// The data directory of each started server, mounted in memory.
    /// </summary>
    private const string DataPath = "/consul/data";

    /// <summary>
    /// The name of each started server's node, which its catalog names once the server has registered it.
    /// </summary>
    private const string NodeName = "c0";

    /// <summary>
    /// The path of the catalog's list of nodes, which names the server's node once sessions can be created on it.
    /// </summary>
    private const string NodesPath = "/v1/catalog/nodes";

    /// <summary>
    /// What the catalog's list of nodes holds once it names the server's node.
    /// </summary>
    private const string NodeEntry = "\"" + NodeName + "\"";

    /// <summary>
    /// Gets the Consul 2.1 server the benchmark runs against.
    /// </summary>
    private static BenchmarkServerDefinition Consul21 { get; } =
        new(
            "consul-21",
            EndpointValue,
            "a running Consul 2.1 server to use instead of starting one",
            (endpoint, cancellationToken) =>
                StartAsync(endpoint, ConsulImages.Image21, cancellationToken)
        );

    /// <summary>
    /// Gets the Consul 2.0 server the benchmark runs against.
    /// </summary>
    private static BenchmarkServerDefinition Consul20 { get; } =
        new(
            "consul-20",
            EndpointValue,
            "a running Consul 2.0 server to use instead of starting one",
            (endpoint, cancellationToken) =>
                StartAsync(endpoint, ConsulImages.Image20, cancellationToken)
        );

    /// <summary>
    /// Gets the benchmark's description for the harness: its project, its servers and its workloads.
    /// </summary>
    public static BenchmarkProvider Provider { get; } =
        new(
            "benchmarks/NCode.Coordination.Consul.Benchmarks",
            "Runs each workload against Consul 2.1, then Consul 2.0, each a single server started in Docker unless its address is given.",
            [Consul21, Consul20],
            [
                BenchmarkWorkloadNames.Occurrence,
                BenchmarkWorkloadNames.RecordSwap,
                BenchmarkWorkloadNames.RecordSwapSpread,
                BenchmarkWorkloadNames.Counter,
                BenchmarkWorkloadNames.CounterHosts,
                BenchmarkWorkloadNames.Lease,
                BenchmarkWorkloadNames.Notification,
                BenchmarkWorkloadNames.RecordWatch,
                BenchmarkWorkloadNames.RecordWatchSpread,
                BenchmarkWorkloadNames.SetAdd,
                BenchmarkWorkloadNames.SetAddHosts,
            ]
        );

    /// <summary>
    /// Connects to the running server at the address given, or starts a container that runs a single server of the
    /// image with its data directory in memory, and waits until the server's catalog names its node.
    /// </summary>
    /// <param name="endpoint">The URL of a running server, or <see langword="null"/> to start one.</param>
    /// <param name="image">The image of the server.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The server, whose resource is the container this method started, if any.</returns>
    private static async ValueTask<BenchmarkServer> StartAsync(
        string? endpoint,
        string image,
        CancellationToken cancellationToken
    )
    {
        if (endpoint is not null)
        {
            var given = new Uri(endpoint);
            return CreateServer(given, null);
        }

        var container = CreateContainer(image);
        try
        {
            await container.StartAsync(cancellationToken);
            var port = container.GetMappedPublicPort(HttpPort);
            var started = new Uri($"http://{container.Hostname}:{port}/");
            return CreateServer(started, container);
        }
        catch
        {
            await container.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// Describes a server for the harness: the provider registered against the address, with the single server
    /// profile, and bound.
    /// </summary>
    /// <param name="address">The URL of the server.</param>
    /// <param name="resource">What the run disposes once it ends, or <see langword="null"/> for a running server.</param>
    /// <returns>The server.</returns>
    private static BenchmarkServer CreateServer(Uri address, IAsyncDisposable? resource)
    {
        var binding = new ProviderBinding(ConsulCoordinationBuilderExtensions.ProviderName);

        return new BenchmarkServer(
            coordination =>
                coordination
                    .AddConsulProvider(options =>
                    {
                        options.Address = address;
                        options.Profile = ConsulProfiles.SingleServer;
                    })
                    .Bind(binding),
            resource
        );
    }

    /// <summary>
    /// Builds a container that runs a single Consul server of an image with its data directory in memory and its
    /// elections timed as in production, publishes its HTTP port to a random host port and waits until the server's
    /// catalog names its node.
    /// </summary>
    /// <param name="image">The image of the server.</param>
    /// <returns>The container, which is not started.</returns>
    private static IContainer CreateContainer(string image)
    {
        var waitStrategy = Wait.ForUnixContainer()
            .UntilHttpRequestIsSucceeded(request =>
                request
                    .ForPort(HttpPort)
                    .ForPath(NodesPath)
                    .ForResponseMessageMatching(NamesTheNodeAsync)
            );

        return new ContainerBuilder(image)
            .WithTmpfsMount(DataPath)
            .WithPortBinding(HttpPort, true)
            .WithEntrypoint("consul")
            .WithCommand(
                "agent",
                "-server",
                "-bootstrap-expect=1",
                $"-node={NodeName}",
                "-client=0.0.0.0",
                $"-data-dir={DataPath}",
                "-hcl=performance { raft_multiplier = 1 }"
            )
            .WithWaitStrategy(waitStrategy)
            .Build();
    }

    /// <summary>
    /// Tells whether the catalog's list of nodes names the server's node, which it does once a session can be created
    /// on it.
    /// </summary>
    /// <param name="response">The answer to a read of the catalog's list of nodes.</param>
    /// <returns>True when the list names the server's node.</returns>
    private static async Task<bool> NamesTheNodeAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();

        return body.Contains(NodeEntry, StringComparison.Ordinal);
    }
}
