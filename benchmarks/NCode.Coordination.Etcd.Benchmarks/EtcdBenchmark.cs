// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using NCode.Coordination.Benchmarks;
using NCode.Coordination.Etcd.Tests.Servers;

namespace NCode.Coordination.Etcd.Benchmarks;

/// <summary>
/// The etcd provider's benchmark: the harness's workloads against etcd 3.7 and etcd 3.5, each a single member started
/// in Docker unless its endpoint is given.
/// </summary>
internal static class EtcdBenchmark
{
    /// <summary>
    /// The name of the endpoint flag's value in the help of each server.
    /// </summary>
    private const string EndpointValue = "url";

    /// <summary>
    /// The port that an etcd member serves its clients on inside its container.
    /// </summary>
    private const ushort ClientPort = 2379;

    /// <summary>
    /// The data directory of each started member, mounted in memory.
    /// </summary>
    private const string DataPath = "/var/lib/etcd";

    /// <summary>
    /// Gets the etcd 3.7 member the benchmark runs against.
    /// </summary>
    private static BenchmarkServerDefinition Etcd37 { get; } =
        new(
            "etcd-37",
            EndpointValue,
            "a running etcd 3.7 member to use instead of starting one",
            (endpoint, cancellationToken) =>
                StartAsync(endpoint, EtcdImages.Image37, cancellationToken)
        );

    /// <summary>
    /// Gets the etcd 3.5 member the benchmark runs against.
    /// </summary>
    private static BenchmarkServerDefinition Etcd35 { get; } =
        new(
            "etcd-35",
            EndpointValue,
            "a running etcd 3.5 member to use instead of starting one",
            (endpoint, cancellationToken) =>
                StartAsync(endpoint, EtcdImages.Image35, cancellationToken)
        );

    /// <summary>
    /// Gets the benchmark's description for the harness: its project, its servers and its workloads.
    /// </summary>
    public static BenchmarkProvider Provider { get; } =
        new(
            "benchmarks/NCode.Coordination.Etcd.Benchmarks",
            "Runs each workload against etcd 3.7, then etcd 3.5, each a single member started in Docker unless its endpoint is given.",
            [Etcd37, Etcd35],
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
    /// Connects to the running member at the endpoint given, or starts a container that runs a single member of the
    /// image with its data directory in memory, and waits until the member answers its health check.
    /// </summary>
    /// <param name="endpoint">The URL of a running member, or <see langword="null"/> to start one.</param>
    /// <param name="image">The image of the member.</param>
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
            var port = container.GetMappedPublicPort(ClientPort);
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
    /// Describes a server for the harness: the provider registered against the endpoint, with the single member
    /// profile, and bound.
    /// </summary>
    /// <param name="endpoint">The URL of the member.</param>
    /// <param name="resource">What the run disposes once it ends, or <see langword="null"/> for a running member.</param>
    /// <returns>The server.</returns>
    private static BenchmarkServer CreateServer(Uri endpoint, IAsyncDisposable? resource)
    {
        var binding = new ProviderBinding(EtcdCoordinationBuilderExtensions.ProviderName);

        return new BenchmarkServer(
            coordination =>
                coordination
                    .AddEtcdProvider(options =>
                    {
                        options.Endpoints.Add(endpoint);
                        options.Profile = EtcdProfiles.SingleMember;
                    })
                    .Bind(binding),
            resource
        );
    }

    /// <summary>
    /// Builds a container that runs a single etcd member of an image with its data directory in memory, publishes its
    /// client port to a random host port and waits until the member answers its health check.
    /// </summary>
    /// <param name="image">The image of the member.</param>
    /// <returns>The container, which is not started.</returns>
    private static IContainer CreateContainer(string image)
    {
        var waitStrategy = Wait.ForUnixContainer()
            .UntilHttpRequestIsSucceeded(request => request.ForPort(ClientPort).ForPath("/health"));

        return new ContainerBuilder(image)
            .WithTmpfsMount(DataPath)
            .WithPortBinding(ClientPort, true)
            .WithCommand(
                "/usr/local/bin/etcd",
                "--data-dir",
                DataPath,
                "--listen-client-urls",
                $"http://0.0.0.0:{ClientPort}",
                "--advertise-client-urls",
                $"http://127.0.0.1:{ClientPort}"
            )
            .WithWaitStrategy(waitStrategy)
            .Build();
    }
}
