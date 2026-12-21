// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Globalization;
using System.Net;
using System.Text;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;

namespace NCode.Coordination.Consul.Tests.Servers;

/// <summary>
/// The Consul servers of one test cluster in Docker, on a network of their own.
/// </summary>
/// <param name="network">The network that the servers share.</param>
/// <param name="servers">The started servers, <c>c0</c>, <c>c1</c> and so on.</param>
internal sealed class ConsulCluster(INetwork network, ImmutableArray<IContainer> servers)
    : IAsyncDisposable
{
    /// <summary>
    /// The port on which a server serves its HTTP API inside its container.
    /// </summary>
    private const ushort HttpPort = 8500;

    // As the PostgreSQL servers' is, each server's data directory is in memory, so each commit's fsync costs a memory
    // write instead of a disk write; no test restarts a server.
    /// <summary>
    /// The data directory of each server, which an in-memory mount holds.
    /// </summary>
    private const string DataPath = "/consul/data";

    /// <summary>
    /// The name of the policy that lets the token of the tests read and write the keys of the provider.
    /// </summary>
    private const string PolicyName = "coordinator";

    /// <summary>
    /// Gets the secret of the initial management token of a server with ACLs, drawn once per test run.
    /// </summary>
    public static string ManagementToken { get; } = Guid.NewGuid().ToString("D");

    /// <summary>
    /// Gets the secret of the token that the tests authenticate with, on a server with ACLs, drawn once per test run.
    /// </summary>
    public static string Token { get; } = Guid.NewGuid().ToString("D");

    /// <summary>
    /// Starts the servers of a cluster without ACLs.
    /// </summary>
    /// <param name="image">The image of each server.</param>
    /// <param name="serverCount">The number of servers.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The started cluster.</returns>
    public static async ValueTask<ConsulCluster> StartAsync(
        string image,
        int serverCount,
        CancellationToken cancellationToken
    )
    {
        return await StartServersAsync(image, serverCount, false, cancellationToken);
    }

    /// <summary>
    /// Starts one server with ACLs turned on and denying by default, and creates the policy and the token of the
    /// tests.
    /// </summary>
    /// <param name="image">The image of the server.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The started cluster of one server.</returns>
    public static async ValueTask<ConsulCluster> StartWithAclsAsync(
        string image,
        CancellationToken cancellationToken
    )
    {
        var cluster = await StartServersAsync(image, 1, true, cancellationToken);
        try
        {
            await cluster.CreateTokenAsync(cancellationToken);
            return cluster;
        }
        catch (Exception exception)
        {
            await ConsulDisposal.DisposeEachAsync([cluster], exception);
            throw;
        }
    }

    /// <summary>
    /// Creates and starts the servers of a cluster.
    /// </summary>
    /// <param name="image">The image of each server.</param>
    /// <param name="serverCount">The number of servers.</param>
    /// <param name="withAcls">Whether each server turns ACLs on.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The started cluster.</returns>
    private static async ValueTask<ConsulCluster> StartServersAsync(
        string image,
        int serverCount,
        bool withAcls,
        CancellationToken cancellationToken
    )
    {
        var networkName = "consul-" + Guid.NewGuid().ToString("N");
        var network = new NetworkBuilder().WithName(networkName).Build();
        var containers = ImmutableArray.CreateBuilder<IContainer>(serverCount);
        for (var index = 0; index < serverCount; ++index)
        {
            var container = CreateServer(image, network, index, serverCount, withAcls);
            containers.Add(container);
        }

        var servers = containers.MoveToImmutable();

        try
        {
            await network.CreateAsync(cancellationToken);
            var starts = new List<Task>(serverCount);
            foreach (var server in servers)
            {
                var start = server.StartAsync(cancellationToken);
                starts.Add(start);
            }

            await Task.WhenAll(starts);

            return new ConsulCluster(network, servers);
        }
        catch (Exception exception)
        {
            IAsyncDisposable[] owned = [.. servers, network];
            await ConsulDisposal.DisposeEachAsync(owned, exception);
            throw;
        }
    }

    /// <summary>
    /// Creates one server, not yet started.
    /// </summary>
    /// <param name="image">The image of the server.</param>
    /// <param name="network">The network that the servers share.</param>
    /// <param name="index">The index of the server.</param>
    /// <param name="serverCount">The number of servers of the cluster.</param>
    /// <param name="withAcls">Whether the server turns ACLs on.</param>
    /// <returns>The container of the server.</returns>
    private static IContainer CreateServer(
        string image,
        INetwork network,
        int index,
        int serverCount,
        bool withAcls
    )
    {
        var name = string.Create(CultureInfo.InvariantCulture, $"c{index}");
        var bootstrapExpect = string.Create(
            CultureInfo.InvariantCulture,
            $"-bootstrap-expect={serverCount}"
        );
        List<string> command =
        [
            "agent",
            "-server",
            bootstrapExpect,
            $"-node={name}",
            "-client=0.0.0.0",
            $"-data-dir={DataPath}",
        ];

        if (serverCount > 1)
        {
            for (var peer = 0; peer < serverCount; ++peer)
            {
                if (peer != index)
                {
                    var retryJoin = string.Create(
                        CultureInfo.InvariantCulture,
                        $"-retry-join=c{peer}"
                    );
                    command.Add(retryJoin);
                }
            }
        }

        if (withAcls)
        {
            command.Add(
                "-hcl=acl { enabled = true, default_policy = \"deny\", tokens { initial_management = \""
                    + ManagementToken
                    + "\" } }"
            );
        }

        // The cluster has a leader once the status endpoint names one, and answers an empty string before.
        var waitStrategy = Wait.ForUnixContainer()
            .UntilHttpRequestIsSucceeded(request =>
                request
                    .ForPort(HttpPort)
                    .ForPath("/v1/status/leader")
                    .ForResponseMessageMatching(HasLeaderAsync)
            );

        return new ContainerBuilder(image)
            .WithNetwork(network)
            .WithNetworkAliases(name)
            .WithTmpfsMount(DataPath)
            .WithPortBinding(HttpPort, assignRandomHostPort: true)
            .WithEntrypoint("consul")
            .WithCommand([.. command])
            .WithWaitStrategy(waitStrategy)
            .Build();
    }

    /// <summary>
    /// Tells whether a response of the status endpoint names a leader.
    /// </summary>
    /// <param name="response">The response.</param>
    /// <returns>True when its body is more than an empty JSON string.</returns>
    private static async Task<bool> HasLeaderAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();

        return body.Trim() is not ("" or "\"\"");
    }

    /// <summary>
    /// Gets the network that the servers share.
    /// </summary>
    private INetwork Network { get; } = network;

    /// <summary>
    /// Gets the started servers.
    /// </summary>
    public ImmutableArray<IContainer> Servers { get; } = servers;

    /// <summary>
    /// Gets the address of each server's HTTP API, on the host.
    /// </summary>
    public ImmutableArray<Uri> Addresses { get; } =
    [
        .. servers.Select(server =>
        {
            var port = server.GetMappedPublicPort(HttpPort);
            var address = string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{port}/");
            return new Uri(address);
        }),
    ];

    /// <summary>
    /// Gets the address of the first server's HTTP API, on the host.
    /// </summary>
    public Uri Address => Addresses[0];

    /// <summary>
    /// Pauses a server, so that it answers nothing until <see cref="UnpauseAsync"/>.
    /// </summary>
    /// <param name="index">The index of the server.</param>
    /// <param name="cancellationToken">The token that cancels the pause.</param>
    /// <returns>A task that completes when the server is paused.</returns>
    public async ValueTask PauseAsync(int index, CancellationToken cancellationToken) =>
        await Servers[index].PauseAsync(cancellationToken);

    /// <summary>
    /// Resumes a server that <see cref="PauseAsync"/> paused.
    /// </summary>
    /// <param name="index">The index of the server.</param>
    /// <param name="cancellationToken">The token that cancels the resume.</param>
    /// <returns>A task that completes when the server runs again.</returns>
    public async ValueTask UnpauseAsync(int index, CancellationToken cancellationToken) =>
        await Servers[index].UnpauseAsync(cancellationToken);

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        IAsyncDisposable[] owned = [.. Servers, Network];
        return ConsulDisposal.DisposeEachAsync(owned, null);
    }

    /// <summary>
    /// Creates the policy that lets a token read and write the keys of the provider and open sessions, and the token
    /// of the tests with that policy.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the requests.</param>
    /// <returns>A task that completes when the token exists.</returns>
    /// <exception cref="InvalidOperationException">A request is not answered with 200.</exception>
    private async ValueTask CreateTokenAsync(CancellationToken cancellationToken)
    {
        using var client = new HttpClient();
        var rules =
            $"key_prefix \\\"{ConsulTestScope.KeyPrefix}\\\" {{ policy = \\\"write\\\" }}\\n"
            + "session_prefix \\\"\\\" { policy = \\\"write\\\" }";
        var policy = $$"""{"Name":"{{PolicyName}}","Rules":"{{rules}}"}""";
        var token = $$"""{"SecretID":"{{Token}}","Policies":[{"Name":"{{PolicyName}}"}]}""";

        await PutAsync(client, "v1/acl/policy", policy, cancellationToken);
        await PutAsync(client, "v1/acl/token", token, cancellationToken);
    }

    /// <summary>
    /// Sends a PUT to the first server as the management token.
    /// </summary>
    /// <param name="client">The client.</param>
    /// <param name="path">The path of the request, relative to the address.</param>
    /// <param name="json">The JSON body.</param>
    /// <param name="cancellationToken">The token that cancels the request.</param>
    /// <returns>A task that completes when the server answers 200.</returns>
    /// <exception cref="InvalidOperationException">The server answers another status.</exception>
    private async ValueTask PutAsync(
        HttpClient client,
        string path,
        string json,
        CancellationToken cancellationToken
    )
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        var requestUri = new Uri(Address, path);
        using var request = new HttpRequestMessage(HttpMethod.Put, requestUri);
        request.Headers.Add("X-Consul-Token", ManagementToken);
        request.Content = content;

        using var response = await client.SendAsync(request, cancellationToken);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            // The status alone, since the request and the answer may hold tokens.
            var status = (int)response.StatusCode;
            throw new InvalidOperationException($"PUT {path} failed with status {status}.");
        }
    }
}
