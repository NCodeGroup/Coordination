// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Globalization;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;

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

    // As the PostgreSQL servers' is, each member's data directory is in memory, so each commit's fsync costs a memory
    // write instead of a disk write and the set suites' fills of 10,000 members fit the test run; no test restarts a
    // member.
    /// <summary>
    /// The data directory of each member, which an in-memory mount holds.
    /// </summary>
    private const string DataPath = "/var/lib/etcd";

    /// <summary>
    /// Gets the password of <see cref="UserName"/>, drawn once per test run.
    /// </summary>
    public static string Password { get; } = "coordinator-" + Guid.NewGuid().ToString("N");

    /// <summary>
    /// Gets the password of the <c>root</c> user, which authentication needs, drawn once per test run.
    /// </summary>
    private static string RootPassword { get; } = "root-" + Guid.NewGuid().ToString("N");

    /// <summary>
    /// Starts the members of a cluster without authentication.
    /// </summary>
    /// <param name="image">The image of each member.</param>
    /// <param name="memberCount">The number of members.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The started cluster.</returns>
    public static async ValueTask<EtcdCluster> StartAsync(
        string image,
        int memberCount,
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
                return CreateMember(image, network, flags);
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
            await EtcdDisposal.DisposeEachAsync(owned, exception);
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
            await EtcdDisposal.DisposeEachAsync([cluster], exception);
            throw;
        }
    }

    /// <summary>
    /// Creates one member, not yet started.
    /// </summary>
    /// <param name="image">The image of the member.</param>
    /// <param name="network">The network that the members share.</param>
    /// <param name="flags">The member's name and the cluster that it starts with.</param>
    /// <returns>The container of the member.</returns>
    private static IContainer CreateMember(string image, INetwork network, EtcdMemberFlags flags)
    {
        var waitStrategy = Wait.ForUnixContainer()
            .UntilHttpRequestIsSucceeded(request => request.ForPort(ClientPort).ForPath("/health"));

        return new ContainerBuilder(image)
            .WithNetwork(network)
            .WithNetworkAliases(flags.Name)
            .WithTmpfsMount(DataPath)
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
    /// Gets the network that the members share.
    /// </summary>
    private INetwork Network { get; } = network;

    /// <summary>
    /// Gets the started members.
    /// </summary>
    public ImmutableArray<IContainer> Members { get; } = members;

    /// <summary>
    /// Gets the client endpoint of each member, on the host.
    /// </summary>
    public ImmutableArray<Uri> Endpoints { get; } =
    [
        .. members.Select(member =>
        {
            var port = member.GetMappedPublicPort(ClientPort);
            var endpoint = string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{port}/");
            return new Uri(endpoint);
        }),
    ];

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
        return EtcdDisposal.DisposeEachAsync(owned, null);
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
