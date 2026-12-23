// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Tests.Servers;

/// <summary>
/// The etcd members of one test cluster in Docker, on a network of their own.
/// </summary>
/// <param name="network">The network that the members share.</param>
/// <param name="members">The started members, <c>m0</c>, <c>m1</c> and so on.</param>
internal sealed class EtcdCluster(INetwork network, ImmutableArray<IContainer> members)
    : IAsyncDisposable
{
    /// <summary>
    /// The name of the user that the tests authenticate as, on a member started with authentication.
    /// </summary>
    public const string UserName = "coordinator";

    /// <summary>
    /// The port on which a member serves clients inside its container.
    /// </summary>
    private const ushort ClientPort = 2379;

    /// <summary>
    /// The port on which a member serves its peers inside its container.
    /// </summary>
    private const ushort PeerPort = 2380;

    // As the PostgreSQL servers' is, the data directory of each member of the shared servers is in memory, so each
    // commit's fsync costs a memory write instead of a disk write and the set suites' fills of 10,000 members fit the
    // test run; a cluster whose members a test restarts keeps it on disk, since a stop empties an in-memory mount.
    /// <summary>
    /// The data directory of each member.
    /// </summary>
    private const string DataPath = "/var/lib/etcd";

    /// <summary>
    /// The index that names no member, for a wait that asks every member.
    /// </summary>
    public const int NoMember = -1;

    /// <summary>
    /// Gets how long a status read waits for a member's answer before the wait counts the member as not agreeing.
    /// </summary>
    private static TimeSpan StatusTimeout { get; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Gets how long a wait for the members to agree on a leader goes on before it fails, 60 seconds: room for a member
    /// that starts again, and an election, on a machine that other test runs load.
    /// </summary>
    private static TimeSpan LeaderLimit { get; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Gets how long a wait for the members to agree on a leader pauses between its rounds of status reads.
    /// </summary>
    private static TimeSpan LeaderPause { get; } = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Gets the password of <see cref="UserName"/>, drawn once per test run.
    /// </summary>
    public static string Password { get; } = "coordinator-" + Guid.NewGuid().ToString("N");

    /// <summary>
    /// Gets the password of the <c>root</c> user, which authentication needs, drawn once per test run.
    /// </summary>
    private static string RootPassword { get; } = "root-" + Guid.NewGuid().ToString("N");

    /// <summary>
    /// Starts the members of a cluster without authentication, each with its data directory in memory.
    /// </summary>
    /// <param name="image">The image of each member.</param>
    /// <param name="memberCount">The number of members.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The started cluster.</returns>
    public static ValueTask<EtcdCluster> StartAsync(
        string image,
        int memberCount,
        CancellationToken cancellationToken
    ) => StartMembersAsync(image, memberCount, MountInMemory, cancellationToken);

    /// <summary>
    /// Starts the members of a cluster without authentication, each with its data directory on its container's disk, so
    /// that a stop and a start of a member keep its data.
    /// </summary>
    /// <param name="image">The image of each member.</param>
    /// <param name="memberCount">The number of members.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The started cluster.</returns>
    public static ValueTask<EtcdCluster> StartOnDiskAsync(
        string image,
        int memberCount,
        CancellationToken cancellationToken
    ) => StartMembersAsync(image, memberCount, KeepOnDisk, cancellationToken);

    /// <summary>
    /// Starts the members of a cluster without authentication.
    /// </summary>
    /// <param name="image">The image of each member.</param>
    /// <param name="memberCount">The number of members.</param>
    /// <param name="mountData">The step that mounts each member's data directory.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The started cluster.</returns>
    private static async ValueTask<EtcdCluster> StartMembersAsync(
        string image,
        int memberCount,
        Func<ContainerBuilder, ContainerBuilder> mountData,
        CancellationToken cancellationToken
    )
    {
        var token = "etcd-" + Guid.NewGuid().ToString("N");
        var network = new NetworkBuilder().WithName(token).Build();
        var names = Enumerable.Range(0, memberCount).Select(index => $"m{index}").ToArray();
        var peers = names.Select(name => $"{name}=http://{name}:{PeerPort}");
        var initial = string.Join(',', peers);
        var containers = names
            .Select(name =>
            {
                var flags = new EtcdMemberFlags(name, initial, token);
                return CreateMember(image, network, flags, mountData);
            })
            .ToImmutableArray();

        try
        {
            await network.CreateAsync(cancellationToken);
            var starts = containers.Select(container => container.StartAsync(cancellationToken));
            await Task.WhenAll(starts);

            return new EtcdCluster(network, containers);
        }
        catch (Exception exception)
        {
            IAsyncDisposable[] owned = [.. containers, network];
            await EtcdDisposal.DisposeEachAsync(owned, exception, TimeProvider.System);
            throw;
        }
    }

    /// <summary>
    /// Starts the members of a cluster, creates <see cref="UserName"/> and turns authentication on.
    /// </summary>
    /// <param name="image">The image of each member.</param>
    /// <param name="memberCount">The number of members.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The started cluster.</returns>
    public static async ValueTask<EtcdCluster> StartAuthenticatedAsync(
        string image,
        int memberCount,
        CancellationToken cancellationToken
    )
    {
        var cluster = await StartAsync(image, memberCount, cancellationToken);
        try
        {
            await cluster.EnableAuthenticationAsync(cancellationToken);
            return cluster;
        }
        catch (Exception exception)
        {
            await EtcdDisposal.DisposeEachAsync([cluster], exception, TimeProvider.System);
            throw;
        }
    }

    /// <summary>
    /// Creates one member, not yet started.
    /// </summary>
    /// <param name="image">The image of the member.</param>
    /// <param name="network">The network that the members share.</param>
    /// <param name="flags">The member's name and the cluster that it starts with.</param>
    /// <param name="mountData">The step that mounts the member's data directory.</param>
    /// <returns>The container of the member.</returns>
    private static IContainer CreateMember(
        string image,
        INetwork network,
        EtcdMemberFlags flags,
        Func<ContainerBuilder, ContainerBuilder> mountData
    )
    {
        var waitStrategy = Wait.ForUnixContainer()
            .UntilHttpRequestIsSucceeded(request => request.ForPort(ClientPort).ForPath("/health"));
        var builder = new ContainerBuilder(image)
            .WithNetwork(network)
            .WithNetworkAliases(flags.Name);
        builder = mountData(builder);

        return builder
            .WithPortBinding(ClientPort, assignRandomHostPort: true)
            .WithCommand(
                "/usr/local/bin/etcd",
                "--name",
                flags.Name,
                "--data-dir",
                DataPath,
                "--listen-client-urls",
                $"http://0.0.0.0:{ClientPort}",
                "--advertise-client-urls",
                $"http://{flags.Name}:{ClientPort}",
                "--listen-peer-urls",
                $"http://0.0.0.0:{PeerPort}",
                "--initial-advertise-peer-urls",
                $"http://{flags.Name}:{PeerPort}",
                "--initial-cluster",
                flags.InitialCluster,
                "--initial-cluster-token",
                flags.ClusterToken,
                "--initial-cluster-state",
                "new"
            )
            .WithWaitStrategy(waitStrategy)
            .Build();
    }

    /// <summary>
    /// Mounts a member's data directory in memory, so each commit's fsync costs a memory write.
    /// </summary>
    /// <param name="builder">The builder of the member's container.</param>
    /// <returns>The builder, with the mount.</returns>
    private static ContainerBuilder MountInMemory(ContainerBuilder builder) =>
        builder.WithTmpfsMount(DataPath);

    /// <summary>
    /// Leaves a member's data directory on its container's disk, so a stop and a start of the member keep its data.
    /// </summary>
    /// <param name="builder">The builder of the member's container.</param>
    /// <returns>The builder, unchanged.</returns>
    private static ContainerBuilder KeepOnDisk(ContainerBuilder builder) => builder;

    /// <summary>
    /// Gets the client endpoint of a member's container on the host.
    /// </summary>
    /// <param name="member">The container of the member.</param>
    /// <returns>The endpoint.</returns>
    private static Uri MappedEndpoint(IContainer member)
    {
        var port = member.GetMappedPublicPort(ClientPort);
        var endpoint = string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{port}/");

        return new Uri(endpoint);
    }

    /// <summary>
    /// Gets the network that the members share.
    /// </summary>
    private INetwork Network { get; } = network;

    /// <summary>
    /// Gets the started members.
    /// </summary>
    public ImmutableArray<IContainer> Members { get; } = members;

    /// <summary>
    /// Gets the client endpoint of each member on the host now, which a start of a stopped member may have moved to
    /// another host port.
    /// </summary>
    public ImmutableArray<Uri> Endpoints => [.. Members.Select(MappedEndpoint)];

    /// <summary>
    /// Gets the client endpoint of a member on the host now, which a start of a stopped member may have moved to
    /// another host port.
    /// </summary>
    /// <param name="index">The index of the member.</param>
    /// <returns>The endpoint of the member.</returns>
    public Uri EndpointOf(int index) => MappedEndpoint(Members[index]);

    /// <summary>
    /// Stops a member, as a shutdown of its machine does.
    /// </summary>
    /// <param name="index">The index of the member.</param>
    /// <param name="cancellationToken">The token that cancels the stop.</param>
    /// <returns>A task that completes when the member is stopped.</returns>
    public async ValueTask StopAsync(int index, CancellationToken cancellationToken) =>
        await Members[index].StopAsync(cancellationToken);

    /// <summary>
    /// Starts a member that <see cref="StopAsync"/> stopped, with the data that its disk kept.
    /// </summary>
    /// <param name="index">The index of the member.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>A task that completes when the member answers its health check.</returns>
    public async ValueTask StartAgainAsync(int index, CancellationToken cancellationToken) =>
        await Members[index].StartAsync(cancellationToken);

    /// <summary>
    /// Waits until every member but one agrees on a leader among them, and returns that leader.
    /// </summary>
    /// <param name="excluded">The index of the member that the wait doesn't ask, or <see cref="NoMember"/>.</param>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>The index of the member that leads the cluster.</returns>
    public async ValueTask<int> WaitForLeaderAsync(
        int excluded,
        CancellationToken cancellationToken
    )
    {
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            var leader = await FindAgreedLeaderAsync(excluded, cancellationToken);
            if (leader != NoMember)
            {
                return leader;
            }

            Assert.True(
                elapsed.Elapsed < LeaderLimit,
                $"The members did not agree on a leader within {LeaderLimit}."
            );
            await Task.Delay(LeaderPause, cancellationToken);
        }
    }

    /// <summary>
    /// Pauses a member, so that it answers nothing until <see cref="UnpauseAsync"/>.
    /// </summary>
    /// <param name="index">The index of the member.</param>
    /// <param name="cancellationToken">The token that cancels the pause.</param>
    /// <returns>A task that completes when the member is paused.</returns>
    public async ValueTask PauseAsync(int index, CancellationToken cancellationToken) =>
        await Members[index].PauseAsync(cancellationToken);

    /// <summary>
    /// Resumes a member that <see cref="PauseAsync"/> paused.
    /// </summary>
    /// <param name="index">The index of the member.</param>
    /// <param name="cancellationToken">The token that cancels the resume.</param>
    /// <returns>A task that completes when the member runs again.</returns>
    public async ValueTask UnpauseAsync(int index, CancellationToken cancellationToken) =>
        await Members[index].UnpauseAsync(cancellationToken);

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        IAsyncDisposable[] owned = [.. Members, Network];
        return EtcdDisposal.DisposeEachAsync(owned, null, TimeProvider.System);
    }

    /// <summary>
    /// Reads the status of every member but one, and returns the member that they all name as their leader, when each
    /// answered and one of them is that leader.
    /// </summary>
    /// <param name="excluded">The index of the member that the read skips, or <see cref="NoMember"/>.</param>
    /// <param name="cancellationToken">The token that cancels the reads.</param>
    /// <returns>The index of the agreed leader, or <see cref="NoMember"/> when the members don't agree yet.</returns>
    private async ValueTask<int> FindAgreedLeaderAsync(
        int excluded,
        CancellationToken cancellationToken
    )
    {
        ulong agreed = 0;
        var leader = NoMember;
        for (var index = 0; index < Members.Length; index++)
        {
            if (index == excluded)
            {
                continue;
            }

            var status = await ReadStatusAsync(index, cancellationToken);
            if (status is null || status.Leader == 0)
            {
                return NoMember;
            }

            if (agreed != 0 && status.Leader != agreed)
            {
                return NoMember;
            }

            agreed = status.Leader;
            if (status.Header?.MemberId == agreed)
            {
                leader = index;
            }
        }

        return leader;
    }

    /// <summary>
    /// Reads the status of one member through a seam of the read's own, as no user.
    /// </summary>
    /// <param name="index">The index of the member.</param>
    /// <param name="cancellationToken">The token that cancels the read.</param>
    /// <returns>The status, or null when the read failed as unavailable, as when the member didn't answer.</returns>
    private async ValueTask<EtcdStatusResponse?> ReadStatusAsync(
        int index,
        CancellationToken cancellationToken
    )
    {
        var endpoint = EndpointOf(index);
        var settings = new EtcdSettings([endpoint], EtcdTestScope.KeyPrefix)
        {
            RequestTimeout = StatusTimeout,
        };
        using var transport = EtcdTransport.Create();
        using var server = new EtcdServer(transport, settings, null);
        try
        {
            return await server.StatusAsync(cancellationToken);
        }
        catch (CoordinationException exception)
            when (exception.Code == CoordinationErrorCodes.Unavailable)
        {
            return null;
        }
    }

    /// <summary>
    /// Creates <c>root</c> and <see cref="UserName"/>, lets the user read and write the keys of the provider, and
    /// turns authentication on.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the commands.</param>
    /// <returns>A task that completes when authentication is on.</returns>
    private async ValueTask EnableAuthenticationAsync(CancellationToken cancellationToken)
    {
        string[][] commands =
        [
            ["user", "add", "root", $"--new-user-password={RootPassword}"],
            ["user", "grant-role", "root", "root"],
            ["role", "add", UserName],
            [
                "role",
                "grant-permission",
                UserName,
                "readwrite",
                EtcdTestScope.KeyPrefix,
                "--prefix=true",
            ],
            ["user", "add", UserName, $"--new-user-password={Password}"],
            ["user", "grant-role", UserName, UserName],
            ["auth", "enable"],
        ];

        foreach (var command in commands)
        {
            var result = await Members[0].ExecAsync(["etcdctl", .. command], cancellationToken);
            if (result.ExitCode != 0)
            {
                // The step alone, since the arguments of a command hold the passwords.
                var step = $"{command[0]} {command[1]}";
                throw new InvalidOperationException(
                    $"etcdctl {step} failed with exit code {result.ExitCode}: {result.Stderr}"
                );
            }
        }
    }
}
