// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Testing;

namespace NCode.Coordination.Etcd.Tests.Conformance;

// etcd's clock advances only by waiting, so the target's clock waits (ADR-1050 rule 10).
// The target drops only its own provider's connections, since every test shares the servers; a fault target's drop
// also pauses or restarts the leader of a cluster that its test class owns (ADR-1055).
internal static class EtcdConformance
{
    /// <summary>
    /// Gets how long a request of a fault target waits for its answer: longer than an election, and shorter than the 7
    /// seconds that a member takes to give up on a paused leader, so the request moves to the next member sooner.
    /// </summary>
    private static TimeSpan FaultRequestTimeout { get; } = TimeSpan.FromSeconds(3);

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
            null,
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
        return CreateTargetAsync(
            cluster.Endpoints,
            EtcdProfiles.Cluster,
            null,
            null,
            cancellationToken
        );
    }

    /// <summary>
    /// Creates the target of one conformance test on the cluster of three members that the test class owns, whose drop
    /// also pauses or restarts the cluster's leader, once the members agree on a leader, and again while the probe finds
    /// the cluster unavailable, as a leader that changes just after the members agree on it makes it.
    /// </summary>
    /// <param name="fault">The cluster that the test class owns.</param>
    /// <param name="cancellationToken">The token that cancels the creation.</param>
    /// <returns>The target of the test.</returns>
    public static async ValueTask<ConformanceTarget> CreateFaultTargetAsync(
        EtcdFaultCluster fault,
        CancellationToken cancellationToken
    )
    {
        Assert.SkipUnless(
            EtcdServers.Enabled,
            $"Set {EtcdServers.EnvironmentVariable}=docker to run the tests against etcd in Docker."
        );

        var cluster = fault.Cluster;
        _ = await cluster.WaitForLeaderAsync(EtcdCluster.NoMember, cancellationToken);
        var endpoints = cluster.Endpoints;
        return await EtcdFaultSupport.WaitUntilAnsweredAsync(
            token => CreateTargetAsync(endpoints, EtcdProfiles.Cluster, null, fault, token),
            cancellationToken
        );
    }

    /// <summary>
    /// Creates a provider over its own connections, probes it as a host's start does, and wraps it in a target whose
    /// clock waits and whose drop closes only the provider's connections and, given a cluster, pauses or restarts its
    /// leader.
    /// </summary>
    /// <param name="endpoints">The endpoints of the members.</param>
    /// <param name="profile">The profile of the provider under test.</param>
    /// <param name="credentials">The user that the provider authenticates with, or null when etcd needs none.</param>
    /// <param name="fault">The cluster whose leader the drop pauses or restarts, or null for a drop alone.</param>
    /// <param name="cancellationToken">The token that cancels the creation.</param>
    /// <returns>The target of the test.</returns>
    private static async ValueTask<ConformanceTarget> CreateTargetAsync(
        ImmutableArray<Uri> endpoints,
        EtcdProfile profile,
        EtcdCredentials? credentials,
        EtcdFaultCluster? fault,
        CancellationToken cancellationToken
    )
    {
        var connections = new EtcdConnections();
        var handler = connections.CreateHandler();
        var transport = EtcdTransport.Create(handler);
        var requestTimeout = fault is null
            ? EtcdSettings.DefaultRequestTimeout
            : FaultRequestTimeout;
        var settings = new EtcdSettings(endpoints, EtcdTestScope.KeyPrefix)
        {
            RequestTimeout = requestTimeout,
        };
        var provider = new EtcdProvider(
            transport,
            profile,
            settings,
            credentials,
            EtcdHostServices.Default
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

        Func<CancellationToken, ValueTask> drop = fault is null
            ? connections.DropAsync
            : token => InjectFaultAsync(fault, connections, token);

        return new ConformanceTarget(provider) { AdvanceClock = WaitAsync, DropConnections = drop };
    }

    /// <summary>
    /// Holds the provider's new connections and drops its open ones before the kit's fault begins, so that each call
    /// after it waits for the leader's pause or stop, and returns the rest of the fault.
    /// </summary>
    /// <param name="fault">The cluster whose leader the fault pauses or restarts.</param>
    /// <param name="connections">The connections of the provider under test.</param>
    /// <param name="cancellationToken">The token that cancels the fault.</param>
    /// <returns>A task that completes when every member agrees on a leader again.</returns>
    private static ValueTask InjectFaultAsync(
        EtcdFaultCluster fault,
        EtcdConnections connections,
        CancellationToken cancellationToken
    )
    {
        // The kit's fault has begun once this returns its task, which happens before the leader is paused or stopped.
        connections.Hold();
        _ = connections.Drop();

        var cluster = fault.Cluster;
        return fault.RestartsLeader
            ? RestartLeaderAsync(cluster, connections, cancellationToken)
            : PauseLeaderAsync(cluster, connections, cancellationToken);
    }

    /// <summary>
    /// Pauses the leader, lets the held connections open, waits until the other members agree on another leader,
    /// resumes the old leader, and waits until every member agrees on a leader again.
    /// </summary>
    /// <param name="cluster">The cluster that the test class owns.</param>
    /// <param name="connections">The connections of the provider under test, which the fault holds.</param>
    /// <param name="cancellationToken">The token that cancels the fault.</param>
    /// <returns>A task that completes when every member agrees on a leader again.</returns>
    private static async ValueTask PauseLeaderAsync(
        EtcdCluster cluster,
        EtcdConnections connections,
        CancellationToken cancellationToken
    )
    {
        int leader;
        try
        {
            leader = await cluster.WaitForLeaderAsync(EtcdCluster.NoMember, cancellationToken);
            await cluster.PauseAsync(leader, cancellationToken);
        }
        finally
        {
            connections.Release();
        }

        try
        {
            _ = await cluster.WaitForLeaderAsync(leader, cancellationToken);
        }
        finally
        {
            await cluster.UnpauseAsync(leader, cancellationToken);
        }

        _ = await cluster.WaitForLeaderAsync(EtcdCluster.NoMember, cancellationToken);
    }

    /// <summary>
    /// Stops the leader, lets the held connections open, waits until the other members agree on another leader, starts
    /// the old leader again, and waits until every member agrees on a leader again.
    /// </summary>
    /// <param name="cluster">The cluster that the test class owns, whose members keep their data on disk.</param>
    /// <param name="connections">The connections of the provider under test, which the fault holds.</param>
    /// <param name="cancellationToken">The token that cancels the fault.</param>
    /// <returns>A task that completes when every member agrees on a leader again.</returns>
    private static async ValueTask RestartLeaderAsync(
        EtcdCluster cluster,
        EtcdConnections connections,
        CancellationToken cancellationToken
    )
    {
        int leader;
        try
        {
            leader = await cluster.WaitForLeaderAsync(EtcdCluster.NoMember, cancellationToken);
            await cluster.StopAsync(leader, cancellationToken);
        }
        finally
        {
            connections.Release();
        }

        try
        {
            _ = await cluster.WaitForLeaderAsync(leader, cancellationToken);
        }
        finally
        {
            await cluster.StartAgainAsync(leader, cancellationToken);
        }

        _ = await cluster.WaitForLeaderAsync(EtcdCluster.NoMember, cancellationToken);
    }

    private static ValueTask WaitAsync(TimeSpan duration, CancellationToken cancellationToken)
    {
        var delay = Task.Delay(duration, cancellationToken);
        return new ValueTask(delay);
    }
}
