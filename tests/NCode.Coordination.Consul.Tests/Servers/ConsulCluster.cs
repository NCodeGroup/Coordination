// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using NCode.Coordination.Consul.Server;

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
    /// The index that names no server, for a wait that asks every server.
    /// </summary>
    public const int NoServer = -1;

    /// <summary>
    /// The port on which a server serves its HTTP API inside its container.
    /// </summary>
    private const ushort HttpPort = 8500;

    /// <summary>
    /// The port on which a server serves the other servers inside its container, which the status endpoint names the
    /// leader by.
    /// </summary>
    private const ushort ServerPort = 8300;

    // As the PostgreSQL servers' is, the data directory of each server of the shared servers is in memory, so each
    // commit's fsync costs a memory write instead of a disk write; a cluster whose servers a test restarts keeps it on
    // disk, since a stop empties an in-memory mount.
    /// <summary>
    /// The data directory of each server.
    /// </summary>
    private const string DataPath = "/consul/data";

    // HashiCorp recommends a Raft multiplier of 1 in production, against the default of 5, so that the servers find a
    // failed leader and elect another in seconds (ADR-1058).
    /// <summary>
    /// The configuration that times each server's elections as in production.
    /// </summary>
    private const string Elections = "-hcl=performance { raft_multiplier = 1 }";

    // Autopilot removes a server that stays down for some seconds from the Raft configuration and adds it back as a
    // non-voter once it returns, promoting it only after 10 seconds of health, so a fault that takes the leader down in
    // that window leaves the other servers without a quorum; HashiCorp's documentation turns the cleanup off in test
    // scenarios (ADR-1058).
    /// <summary>
    /// The configuration that keeps each server of a cluster of more than one a voter while it is down.
    /// </summary>
    private const string KeepDownServers = "-hcl=autopilot { cleanup_dead_servers = false }";

    // Consul 2.0.4 applies the handshake timeout, 5 seconds by default, also to the wait between two requests on a
    // reused RPC stream of another server: it closes a stream that waits longer, and a write that a follower then
    // forwards to the leader on it fails with "rpc error making call: EOF", which the follower's HTTP API answers
    // with 500. Consul 2.1.1 closes no such stream, so only a server of 2.0 turns the timeout off (#221).
    /// <summary>
    /// The configuration that keeps a Consul 2.0 server from closing another server's idle RPC stream.
    /// </summary>
    private const string KeepIdleStreams = "-hcl=limits { rpc_handshake_timeout = \"0s\" }";

    /// <summary>
    /// The name of the policy that lets the token of the tests read and write the keys of the provider.
    /// </summary>
    private const string PolicyName = "coordinator";

    /// <summary>
    /// The header that carries a request's ACL token.
    /// </summary>
    private const string TokenHeader = "X-Consul-Token";

    /// <summary>
    /// The path of the catalog's list of nodes, relative to a server's address.
    /// </summary>
    private const string NodesPath = "v1/catalog/nodes";

    /// <summary>
    /// The property of a node in the catalog's list that holds its name.
    /// </summary>
    private const string NodeProperty = "Node";

    /// <summary>
    /// What a failed wait for the catalog's nodes reports when no read answered.
    /// </summary>
    private const string NoAnswer = "none";

    /// <summary>
    /// What a failed wait for the catalog's nodes reports when the last read answered a list that lacks a server's
    /// node.
    /// </summary>
    private const string MissingNode = "a list that lacks a server's node";

    /// <summary>
    /// Gets how long a read of a server's leader waits for its answer before the wait counts the server as not
    /// agreeing.
    /// </summary>
    private static TimeSpan StatusTimeout { get; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Gets how long a wait for the servers to agree on a leader goes on before it fails, 60 seconds: room for a server
    /// that starts again, and an election, on a machine that other test runs load.
    /// </summary>
    private static TimeSpan LeaderLimit { get; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Gets how long a wait for the servers to agree on a leader pauses between its rounds of reads.
    /// </summary>
    private static TimeSpan LeaderPause { get; } = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Gets how long a wait for the catalog to name every server's node goes on before it fails, 60 seconds: room for a
    /// leader that registers the servers' nodes on a machine that other test runs load.
    /// </summary>
    private static TimeSpan NodeLimit { get; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Gets how long a wait for the catalog to name every server's node pauses between its reads.
    /// </summary>
    private static TimeSpan NodePause { get; } = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Gets the secret of the initial management token of a server with ACLs, drawn once per test run.
    /// </summary>
    public static string ManagementToken { get; } = Guid.NewGuid().ToString("D");

    /// <summary>
    /// Gets the secret of the token that the tests authenticate with, on a server with ACLs, drawn once per test run.
    /// </summary>
    public static string Token { get; } = Guid.NewGuid().ToString("D");

    /// <summary>
    /// Starts the servers of a cluster without ACLs, each with its data directory in memory.
    /// </summary>
    /// <param name="image">The image of each server.</param>
    /// <param name="serverCount">The number of servers.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The started cluster.</returns>
    public static ValueTask<ConsulCluster> StartAsync(
        string image,
        int serverCount,
        CancellationToken cancellationToken
    )
    {
        var shape = new ConsulClusterShape(image, serverCount);
        return StartServersAsync(shape, cancellationToken);
    }

    /// <summary>
    /// Starts the servers of a cluster without ACLs, each with its data directory on its container's disk, so that a
    /// stop and a start of a server keep its data.
    /// </summary>
    /// <param name="image">The image of each server.</param>
    /// <param name="serverCount">The number of servers.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The started cluster.</returns>
    public static ValueTask<ConsulCluster> StartOnDiskAsync(
        string image,
        int serverCount,
        CancellationToken cancellationToken
    )
    {
        var shape = new ConsulClusterShape(image, serverCount) { OnDisk = true };
        return StartServersAsync(shape, cancellationToken);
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
        var shape = new ConsulClusterShape(image, 1) { WithAcls = true };
        var cluster = await StartServersAsync(shape, cancellationToken);
        try
        {
            await cluster.CreateTokenAsync(cancellationToken);
            return cluster;
        }
        catch (Exception exception)
        {
            await ConsulDisposal.DisposeEachAsync([cluster], exception, TimeProvider.System);
            throw;
        }
    }

    /// <summary>
    /// Creates and starts the servers of a cluster.
    /// </summary>
    /// <param name="shape">The image, the number of servers, whether ACLs are on and where the data lives.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The started cluster.</returns>
    private static async ValueTask<ConsulCluster> StartServersAsync(
        ConsulClusterShape shape,
        CancellationToken cancellationToken
    )
    {
        var serverCount = shape.ServerCount;
        var networkName = "consul-" + Guid.NewGuid().ToString("N");
        var network = new NetworkBuilder().WithName(networkName).Build();
        var containers = ImmutableArray.CreateBuilder<IContainer>(serverCount);
        for (var index = 0; index < serverCount; ++index)
        {
            var container = CreateServer(shape, network, index);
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

            // A server's start waits only until the status endpoint names a leader, which registers the servers' nodes
            // some time later, and a session created on a server whose node isn't in the catalog yet fails.
            var cluster = new ConsulCluster(network, servers);
            await cluster.WaitForNodesAsync(shape.WithAcls, cancellationToken);

            return cluster;
        }
        catch (Exception exception)
        {
            IAsyncDisposable[] owned = [.. servers, network];
            await ConsulDisposal.DisposeEachAsync(owned, exception, TimeProvider.System);
            throw;
        }
    }

    /// <summary>
    /// Creates one server, not yet started.
    /// </summary>
    /// <param name="shape">The image, the number of servers, whether ACLs are on and where the data lives.</param>
    /// <param name="network">The network that the servers share.</param>
    /// <param name="index">The index of the server.</param>
    /// <returns>The container of the server.</returns>
    private static IContainer CreateServer(ConsulClusterShape shape, INetwork network, int index)
    {
        var serverCount = shape.ServerCount;
        var name = NodeNameOf(index);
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
            Elections,
        ];

        if (string.Equals(shape.Image, ConsulImages.Image20, StringComparison.Ordinal))
        {
            command.Add(KeepIdleStreams);
        }

        if (serverCount > 1)
        {
            command.Add(KeepDownServers);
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

        if (shape.WithAcls)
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

        var builder = new ContainerBuilder(shape.Image)
            .WithNetwork(network)
            .WithNetworkAliases(name);
        if (!shape.OnDisk)
        {
            builder = builder.WithTmpfsMount(DataPath);
        }

        return builder
            .WithPortBinding(HttpPort, assignRandomHostPort: true)
            .WithEntrypoint("consul")
            .WithCommand([.. command])
            .WithWaitStrategy(waitStrategy)
            .Build();
    }

    /// <summary>
    /// Gets the name of a server's node, <c>c0</c>, <c>c1</c> and so on, which is also its name on the network.
    /// </summary>
    /// <param name="index">The index of the server.</param>
    /// <returns>The name.</returns>
    private static string NodeNameOf(int index) =>
        string.Create(CultureInfo.InvariantCulture, $"c{index}");

    /// <summary>
    /// Tells whether the catalog's list of nodes, as a server answers it, names the node of every server of a cluster.
    /// </summary>
    /// <param name="body">The body of the answer.</param>
    /// <param name="serverCount">The number of servers.</param>
    /// <returns>True when the body is a JSON array that holds a node named for each server.</returns>
    internal static bool NamesEveryServer(string body, int serverCount)
    {
        var nodes = JsonSerializer.Deserialize<JsonElement>(body);
        if (nodes.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        var named = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in nodes.EnumerateArray())
        {
            if (
                node.ValueKind == JsonValueKind.Object
                && node.TryGetProperty(NodeProperty, out var name)
                && name.ValueKind == JsonValueKind.String
                && name.GetString() is { } text
            )
            {
                named.Add(text);
            }
        }

        for (var index = 0; index < serverCount; index++)
        {
            var expected = NodeNameOf(index);
            if (!named.Contains(expected))
            {
                return false;
            }
        }

        return true;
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
    /// Finds the leader that every server but one names, from the address that each server named its leader by and the
    /// address by which the servers name each server.
    /// </summary>
    /// <param name="named">
    /// The address that each server named its leader by, empty when it named none, or null when it didn't answer.
    /// </param>
    /// <param name="own">The address by which the servers name each server.</param>
    /// <param name="excluded">The index of the server whose answer is skipped, or <see cref="NoServer"/>.</param>
    /// <returns>
    /// The index of the leader when every other server answered, they all name the same server and that server is one
    /// of them; otherwise <see cref="NoServer"/>.
    /// </returns>
    internal static int AgreedLeader(
        IReadOnlyList<string?> named,
        IReadOnlyList<string> own,
        int excluded
    )
    {
        string? agreed = null;
        var leader = NoServer;
        for (var index = 0; index < named.Count; index++)
        {
            if (index == excluded)
            {
                continue;
            }

            var answer = named[index];
            if (string.IsNullOrEmpty(answer))
            {
                return NoServer;
            }

            if (agreed is not null && !string.Equals(answer, agreed, StringComparison.Ordinal))
            {
                return NoServer;
            }

            agreed = answer;
            if (string.Equals(answer, own[index], StringComparison.Ordinal))
            {
                leader = index;
            }
        }

        return leader;
    }

    /// <summary>
    /// Reads the leader that one server names, through a seam of the read's own, as no token.
    /// </summary>
    /// <param name="address">The address of the server's HTTP API on the host.</param>
    /// <param name="cancellationToken">The token that cancels the read.</param>
    /// <returns>
    /// The address that the server names its leader by, empty when it names none, or null when the read failed as
    /// unavailable, as when the server didn't answer.
    /// </returns>
    internal static async ValueTask<string?> ReadLeaderAsync(
        Uri address,
        CancellationToken cancellationToken
    )
    {
        var settings = new ConsulSettings(address, ConsulTestScope.KeyPrefix)
        {
            RequestTimeout = StatusTimeout,
        };
        using var transport = ConsulTransport.Create();
        var server = new ConsulServer(transport, settings);
        try
        {
            return await server.LeaderAsync(cancellationToken);
        }
        catch (CoordinationException exception)
            when (exception.Code == CoordinationErrorCodes.Unavailable)
        {
            return null;
        }
    }

    /// <summary>
    /// Gets the address of a server's HTTP API on the host.
    /// </summary>
    /// <param name="server">The container of the server.</param>
    /// <returns>The address.</returns>
    private static Uri MappedAddress(IContainer server)
    {
        var port = server.GetMappedPublicPort(HttpPort);
        var address = string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{port}/");

        return new Uri(address);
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
    /// Gets the address of each server's HTTP API on the host now, which a start of a stopped server may have moved to
    /// another host port.
    /// </summary>
    public ImmutableArray<Uri> Addresses => [.. Servers.Select(MappedAddress)];

    /// <summary>
    /// Gets the address of the first server's HTTP API on the host now.
    /// </summary>
    public Uri Address => AddressOf(0);

    /// <summary>
    /// Gets the address of a server's HTTP API on the host now, which a start of a stopped server may have moved to
    /// another host port.
    /// </summary>
    /// <param name="index">The index of the server.</param>
    /// <returns>The address of the server.</returns>
    public Uri AddressOf(int index) => MappedAddress(Servers[index]);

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

    /// <summary>
    /// Stops a server, as a shutdown of its machine does.
    /// </summary>
    /// <param name="index">The index of the server.</param>
    /// <param name="cancellationToken">The token that cancels the stop.</param>
    /// <returns>A task that completes when the server is stopped.</returns>
    public async ValueTask StopAsync(int index, CancellationToken cancellationToken) =>
        await Servers[index].StopAsync(cancellationToken);

    /// <summary>
    /// Starts a server that <see cref="StopAsync"/> stopped, with the data that its disk kept.
    /// </summary>
    /// <param name="index">The index of the server.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>A task that completes when the server names a leader.</returns>
    public async ValueTask StartAgainAsync(int index, CancellationToken cancellationToken) =>
        await Servers[index].StartAsync(cancellationToken);

    /// <summary>
    /// Waits until every server but one agrees on a leader among them, and returns that leader.
    /// </summary>
    /// <param name="excluded">The index of the server that the wait doesn't ask, or <see cref="NoServer"/>.</param>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>The index of the server that leads the cluster.</returns>
    public async ValueTask<int> WaitForLeaderAsync(
        int excluded,
        CancellationToken cancellationToken
    )
    {
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            var leader = await FindAgreedLeaderAsync(excluded, cancellationToken);
            if (leader != NoServer)
            {
                return leader;
            }

            Assert.True(
                elapsed.Elapsed < LeaderLimit,
                $"The servers did not agree on a leader within {LeaderLimit}."
            );
            await Task.Delay(LeaderPause, cancellationToken);
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        IAsyncDisposable[] owned = [.. Servers, Network];
        return ConsulDisposal.DisposeEachAsync(owned, null, TimeProvider.System);
    }

    /// <summary>
    /// Reads the leader that every server but one names, and returns it when each answered, they all name the same
    /// server and that server is one of them.
    /// </summary>
    /// <param name="excluded">The index of the server that the read skips, or <see cref="NoServer"/>.</param>
    /// <param name="cancellationToken">The token that cancels the reads.</param>
    /// <returns>The index of the agreed leader, or <see cref="NoServer"/> when the servers don't agree yet.</returns>
    private async ValueTask<int> FindAgreedLeaderAsync(
        int excluded,
        CancellationToken cancellationToken
    )
    {
        var named = new string?[Servers.Length];
        var own = new string[Servers.Length];
        for (var index = 0; index < Servers.Length; index++)
        {
            own[index] = string.Empty;
            if (index == excluded)
            {
                continue;
            }

            var address = AddressOf(index);
            named[index] = await ReadLeaderAsync(address, cancellationToken);
            own[index] = ServerAddressOf(index);
        }

        return AgreedLeader(named, own, excluded);
    }

    /// <summary>
    /// Waits until the catalog names the node of every server, which the leader registers after the servers agree on
    /// it, so a session that a test creates on any server finds its node.
    /// </summary>
    /// <param name="withAcls">True when the servers turn ACLs on, so the read goes as the initial management token.</param>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>A task that completes when the catalog names every server's node.</returns>
    private async ValueTask WaitForNodesAsync(bool withAcls, CancellationToken cancellationToken)
    {
        using var client = new HttpClient();
        var requestUri = new Uri(Address, NodesPath);

        // The limit bounds the whole wait, a read that hangs included, which the client's own timeout, 100 seconds,
        // would end after the limit.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(NodeLimit);
        var last = NoAnswer;
        try
        {
            while (true)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
                if (withAcls)
                {
                    request.Headers.Add(TokenHeader, ManagementToken);
                }

                using var response = await client.SendAsync(request, limit.Token);
                last = string.Create(
                    CultureInfo.InvariantCulture,
                    $"status {(int)response.StatusCode}"
                );
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    var body = await response.Content.ReadAsStringAsync(limit.Token);
                    if (NamesEveryServer(body, Servers.Length))
                    {
                        return;
                    }

                    last = MissingNode;
                }

                await Task.Delay(NodePause, limit.Token);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Assert.Fail(
                $"The catalog did not name every server's node within {NodeLimit}; its last answer was {last}."
            );
        }
    }

    /// <summary>
    /// Gets the address by which the servers name a server among them, its address on their network and the port it
    /// serves them on.
    /// </summary>
    /// <param name="index">The index of the server.</param>
    /// <returns>The address, such as <c>172.18.0.2:8300</c>.</returns>
    private string ServerAddressOf(int index)
    {
        var ip = Servers[index].IpAddress;

        return string.Create(CultureInfo.InvariantCulture, $"{ip}:{ServerPort}");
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
        request.Headers.Add(TokenHeader, ManagementToken);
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
