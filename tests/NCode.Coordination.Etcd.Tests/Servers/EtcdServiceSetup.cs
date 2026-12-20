// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Server;

namespace NCode.Coordination.Etcd.Tests.Servers;

/// <summary>
/// Builds a service under test over a seam to etcd, as the tests' user, and the leases of that seam, gives each test
/// class instance a keyspace of its own, and disposes what it built with the test class.
/// </summary>
/// <typeparam name="TService">The type of the service under test.</typeparam>
/// <param name="servers">The etcd servers that the tests run against.</param>
/// <param name="createService">Builds the service over the seam, its leases and the names of the etcd keys.</param>
internal sealed class EtcdServiceSetup<TService>(
    EtcdServers servers,
    Func<EtcdServer, EtcdLeases, EtcdKeys, TService> createService
) : IDisposable
{
    /// <summary>
    /// Gets the disposables that the setup disposes.
    /// </summary>
    private EtcdTestScope Scope { get; } = new();

    /// <summary>
    /// Gets the etcd servers that the tests run against.
    /// </summary>
    private EtcdServers Servers { get; } = servers;

    /// <summary>
    /// Gets the function that builds the service.
    /// </summary>
    private Func<EtcdServer, EtcdLeases, EtcdKeys, TService> CreateService { get; } = createService;

    /// <summary>
    /// Gets the keyspace of a new identity, so each test class instance keeps its own keys.
    /// </summary>
    public Keyspace Keyspace { get; } = CreateKeyspace();

    /// <summary>
    /// Gets the names of the etcd keys under the tests' prefix.
    /// </summary>
    public EtcdKeys Keys { get; } = new(EtcdTestScope.KeyPrefix);

    /// <inheritdoc />
    public void Dispose() => Scope.Dispose();

    /// <summary>
    /// Builds the service over the authenticated single member of a release.
    /// </summary>
    /// <param name="release">The release of etcd.</param>
    /// <returns>The seam and the service.</returns>
    public (EtcdServer Server, TService Service) Create(string release)
    {
        var single = Servers.Single(release);
        return CreateAt(single.Endpoints);
    }

    /// <summary>
    /// Builds the service over a closed port, for a test that throws in a guard before the seam sends anything.
    /// </summary>
    /// <returns>The seam and the service.</returns>
    public (EtcdServer Server, TService Service) CreateUnreached()
    {
        var endpoint = new Uri("http://127.0.0.1:1/");
        return CreateAt([endpoint]);
    }

    /// <summary>
    /// Builds the service over endpoints.
    /// </summary>
    /// <param name="endpoints">The endpoints of the members.</param>
    /// <param name="maxResponseBytes">The most bytes that the seam reads of an answer.</param>
    /// <returns>The seam and the service.</returns>
    public (EtcdServer Server, TService Service) CreateAt(
        ImmutableArray<Uri> endpoints,
        int maxResponseBytes = EtcdSettings.DefaultMaxResponseBytes
    )
    {
        var settings = new EtcdSettings(endpoints, EtcdTestScope.KeyPrefix)
        {
            MaxResponseBytes = maxResponseBytes,
        };
        var transport = EtcdTransport.Create();
        var server = new EtcdServer(transport, settings, EtcdTestScope.User);
        Scope.Own(server);
        Scope.Own(transport);

        var leases = new EtcdLeases(server, TimeProvider.System);
        var service = CreateService(server, leases, Keys);

        return (server, service);
    }

    /// <summary>
    /// Creates a keyspace of a new identity.
    /// </summary>
    /// <returns>The keyspace.</returns>
    private static Keyspace CreateKeyspace()
    {
        var id = Guid.NewGuid();
        return new Keyspace("tests", id);
    }
}
