// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Testing;

namespace NCode.Coordination.Etcd.Tests.Conformance;

// etcd's clock advances only by waiting, so the target's clock waits. Each contract test writes under a keyspace of its
// own, so the tests share the servers.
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

        return CreateTarget(
            servers.Single(release).Endpoints,
            EtcdProfiles.SingleMember,
            EtcdTestScope.User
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

        return CreateTarget(servers.Cluster(release).Endpoints, EtcdProfiles.Cluster, null);
    }

    /// <summary>
    /// Creates a provider over its own transport and wraps it in a target whose clock waits.
    /// </summary>
    /// <param name="endpoints">The endpoints of the members.</param>
    /// <param name="profile">The profile of the provider under test.</param>
    /// <param name="credentials">The user that the provider authenticates with, or null when etcd needs none.</param>
    /// <returns>The target of the test.</returns>
    private static ValueTask<ConformanceTarget> CreateTarget(
        ImmutableArray<Uri> endpoints,
        EtcdProfile profile,
        EtcdCredentials? credentials
    )
    {
        var provider = new EtcdProvider(
            EtcdTransport.Create(),
            profile,
            new EtcdSettings(endpoints, EtcdTestScope.KeyPrefix),
            credentials,
            TimeProvider.System
        );

        return ValueTask.FromResult(new ConformanceTarget(provider) { AdvanceClock = WaitAsync });
    }

    /// <summary>
    /// Advances the clock of the provider by waiting.
    /// </summary>
    /// <param name="duration">The time to wait.</param>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>A task that completes when the time has passed.</returns>
    private static ValueTask WaitAsync(TimeSpan duration, CancellationToken cancellationToken) =>
        new(Task.Delay(duration, cancellationToken));
}
