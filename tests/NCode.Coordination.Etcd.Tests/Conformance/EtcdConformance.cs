// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Microsoft.Extensions.Logging.Abstractions;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Testing;

namespace NCode.Coordination.Etcd.Tests.Conformance;

// etcd's clock advances only by waiting, so the target's clock waits (ADR-1050 rule 10).
// The target drops only its own provider's connections, since every test shares the servers.
internal static class EtcdConformance
{
    /// <summary>
    /// Creates the target of one conformance test on the authenticated single member of a release.
    /// </summary>
    /// <param name="servers">The servers that the test run started.</param>
    /// <param name="release">The release, <see cref="EtcdImages.Release37"/> or <see cref="EtcdImages.Release35"/>.</param>
    /// <param name="cancellationToken">The token that cancels the creation.</param>
    /// <returns>The target of the test.</returns>
    public static ValueTask<ConformanceTarget> CreateSingleTargetAsync(
        EtcdServers servers,
        string release,
        CancellationToken cancellationToken
    )
    {
        Assert.SkipUnless(
            EtcdServers.Enabled,
            $"Set {EtcdServers.EnvironmentVariable}=docker to run the tests against etcd in Docker."
        );

        var single = servers.Single(release);
        return CreateTargetAsync(
            single.Endpoints,
            EtcdProfiles.SingleMember,
            EtcdTestScope.User,
            cancellationToken
        );
    }

    /// <summary>
    /// Creates the target of one conformance test on the cluster of three members of a release.
    /// </summary>
    /// <param name="servers">The servers that the test run started.</param>
    /// <param name="release">The release, <see cref="EtcdImages.Release37"/> or <see cref="EtcdImages.Release35"/>.</param>
    /// <param name="cancellationToken">The token that cancels the creation.</param>
    /// <returns>The target of the test.</returns>
    public static ValueTask<ConformanceTarget> CreateClusterTargetAsync(
        EtcdServers servers,
        string release,
        CancellationToken cancellationToken
    )
    {
        Assert.SkipUnless(
            EtcdServers.Enabled,
            $"Set {EtcdServers.EnvironmentVariable}=docker to run the tests against etcd in Docker."
        );

        var cluster = servers.Cluster(release);
        return CreateTargetAsync(cluster.Endpoints, EtcdProfiles.Cluster, null, cancellationToken);
    }

    /// <summary>
    /// Creates a provider over its own connections, probes it as a host's start does, and wraps it in a target whose
    /// clock waits and whose drop closes only the provider's connections.
    /// </summary>
    /// <param name="endpoints">The endpoints of the members.</param>
    /// <param name="profile">The profile of the provider under test.</param>
    /// <param name="credentials">The user that the provider authenticates with, or null when etcd needs none.</param>
    /// <param name="cancellationToken">The token that cancels the creation.</param>
    /// <returns>The target of the test.</returns>
    private static async ValueTask<ConformanceTarget> CreateTargetAsync(
        ImmutableArray<Uri> endpoints,
        EtcdProfile profile,
        EtcdCredentials? credentials,
        CancellationToken cancellationToken
    )
    {
        var connections = new EtcdConnections();
        var handler = connections.CreateHandler();
        var transport = EtcdTransport.Create(handler);
        var settings = new EtcdSettings(endpoints, EtcdTestScope.KeyPrefix);
        var provider = new EtcdProvider(
            transport,
            profile,
            settings,
            credentials,
            TimeProvider.System,
            NullLoggerFactory.Instance
        );

        try
        {
            await provider.ProbeAsync(cancellationToken);
        }
        catch
        {
            provider.Dispose();
            throw;
        }

        return new ConformanceTarget(provider)
        {
            AdvanceClock = WaitAsync,
            DropConnections = connections.DropAsync,
        };
    }

    private static ValueTask WaitAsync(TimeSpan duration, CancellationToken cancellationToken)
    {
        var delay = Task.Delay(duration, cancellationToken);
        return new ValueTask(delay);
    }
}
