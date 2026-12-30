// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using NCode.Coordination.Resp.Server;
using NCode.Coordination.Resp.Tests.Servers;
using NCode.Coordination.Testing;
using StackExchange.Redis;

namespace NCode.Coordination.Resp.Tests.Conformance;

// The server's clock advances only by waiting, so the target's clock waits.
// The target drops only its own provider's connections, by client name, since every test shares the servers.
// An existing server's target drops none, since a managed cache can refuse CLIENT LIST and CLIENT KILL.
internal static class RespConformance
{
    private const string ClientNamePrefix = "conformance-";

    /// <summary>
    /// Creates the target of one conformance test: a provider connected to the servers at an endpoint under a client
    /// name of its own, so the target's drop kills only its own connections, and a clock that advances by waiting.
    /// </summary>
    /// <param name="endpoint">The <c>host:port</c> list of the servers.</param>
    /// <param name="profile">The profile of the provider under test.</param>
    /// <param name="cancellationToken">The token that cancels the creation.</param>
    /// <returns>The target of the test.</returns>
    public static async ValueTask<ConformanceTarget> CreateTargetAsync(
        string endpoint,
        RespProfile profile,
        CancellationToken cancellationToken
    )
    {
        Assert.SkipUnless(
            RespServers.Enabled,
            $"Set {RespServers.EnvironmentVariable}=docker to run the tests against Valkey and Garnet in Docker."
        );

        var clientName = ClientNamePrefix + Guid.NewGuid().ToString("N");
        var provider = await ConnectAsync(endpoint, clientName, profile, cancellationToken);

        return new ConformanceTarget(provider)
        {
            AdvanceClock = WaitAsync,
            DropConnections = ct => DropConnectionsAsync(endpoint, clientName, ct),
        };
    }

    /// <summary>
    /// Creates the target of one conformance test against an existing Valkey server that the tests don't start, such
    /// as a managed cache: a provider connected under a client name of its own, and a clock that advances by waiting.
    /// The target drops no connection, since such a server can refuse the commands that list and end clients, so the
    /// runs that drop connections skip; the test skips while no existing server is named.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the creation.</param>
    /// <returns>The target of the test.</returns>
    public static async ValueTask<ConformanceTarget> CreateExistingServerTargetAsync(
        CancellationToken cancellationToken
    )
    {
        var configuration = RespExistingServer.Configuration;
        if (configuration is null)
        {
            Assert.Skip(RespExistingServer.SkipReason);
            throw new UnreachableException();
        }

        var clientName = ClientNamePrefix + Guid.NewGuid().ToString("N");
        var provider = await ConnectAsync(
            configuration,
            clientName,
            RespProfiles.Valkey,
            cancellationToken
        );

        return new ConformanceTarget(provider) { AdvanceClock = WaitAsync };
    }

    /// <summary>
    /// Connects a provider to the servers that a StackExchange.Redis configuration string names, under a client name,
    /// and runs its startup probe, disposing the provider when the probe fails.
    /// </summary>
    /// <param name="configuration">The configuration string of the servers, such as a <c>host:port</c> list.</param>
    /// <param name="clientName">The client name of the provider's connections.</param>
    /// <param name="profile">The profile of the provider under test.</param>
    /// <param name="cancellationToken">The token that cancels the connection.</param>
    /// <returns>The provider, once its probe has passed.</returns>
    private static async ValueTask<RespProvider> ConnectAsync(
        string configuration,
        string clientName,
        RespProfile profile,
        CancellationToken cancellationToken
    )
    {
        var connection = new RespConnection(
            async ct =>
            {
                var options = ConfigurationOptions.Parse(configuration);
                options.ClientName = clientName;
                var connecting = ConnectionMultiplexer.ConnectAsync(options);
                return await connecting.WaitAsync(ct);
            },
            owned: true
        );
        var provider = new RespProvider(connection, profile);

        try
        {
            await provider.ProbeAsync(cancellationToken);
        }
        catch
        {
            await provider.DisposeAsync();
            throw;
        }

        return provider;
    }

    /// <summary>
    /// Kills every connection that the provider under test holds, on every node, so a test sees the provider recover
    /// from a dropped connection without disturbing the other tests that share the servers.
    /// </summary>
    /// <param name="endpoint">The <c>host:port</c> list of the servers.</param>
    /// <param name="clientName">The client name that only the provider under test uses.</param>
    /// <param name="cancellationToken">The token that cancels the drop.</param>
    /// <returns>A task that completes when the connections are killed.</returns>
    private static async ValueTask DropConnectionsAsync(
        string endpoint,
        string clientName,
        CancellationToken cancellationToken
    )
    {
        await using var admin = await RespNodes.ConnectAdminAsync(endpoint, cancellationToken);

        long killed = 0;
        foreach (var server in admin.GetServers())
        {
            var listing = server.ClientListAsync();
            var clients = await listing.WaitAsync(cancellationToken);
            foreach (var client in clients)
            {
                if (!string.Equals(client.Name, clientName, StringComparison.Ordinal))
                    continue;

                var killing = server.ClientKillAsync(client.Id, null, null, true);
                var count = await killing.WaitAsync(cancellationToken);
                killed += count;
            }
        }

        Assert.True(killed > 0, "The drop found no connection of the provider to kill.");
    }

    private static ValueTask WaitAsync(TimeSpan duration, CancellationToken cancellationToken)
    {
        var delay = Task.Delay(duration, cancellationToken);
        return new ValueTask(delay);
    }
}
