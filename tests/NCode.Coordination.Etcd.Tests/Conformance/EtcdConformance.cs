// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Testing;

namespace NCode.Coordination.Etcd.Tests.Conformance;

// etcd's clock advances only by waiting, so the target's clock waits (ADR-1050 rule 10).
// The target drops only its own provider's connections, since every test shares the servers; a fault target's drop
// also pauses or restarts the leader of a cluster that its test class owns (ADR-1055). A restart target's members
// commit to their disks, so its tests that let a session end open a longer session (ADR-1055 rule 1).
internal static class EtcdConformance
{
    /// <summary>
    /// Gets the request timeout of a target with no fault, 60 seconds, which a machine loaded by other test runs
    /// still answers within while a test fills a set of the largest size one member at a time.
    /// </summary>
    private static TimeSpan LoadedRequestTimeout { get; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Gets the time to live of a session that a test lets end on a cluster whose fault restarts its leader, 6 seconds.
    /// </summary>
    private static TimeSpan RestartSessionDuration { get; } = TimeSpan.FromSeconds(6);

    /// <summary>
    /// Gets the longest that a session of <see cref="RestartSessionDuration"/> lasts after its opening, 10 seconds:
    /// its time to live, and 4 seconds for the leader to end it on a machine that other test runs load.
    /// </summary>
    private static TimeSpan RestartSessionLongestEnd { get; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets the time to live of a session that a test lets end on a cluster whose fault restarts its leader.
    /// </summary>
    private static TimeToLive RestartSessionTimeToLive { get; } = new(RestartSessionDuration);

    /// <summary>
    /// Gets how a cluster whose fault restarts its leader times the sessions that a test lets end: each commit of its
    /// members waits on a disk, which a machine loaded by other test runs slows, so a test has 3 seconds rather than 1
    /// to write and read what a session holds before the session ends.
    /// </summary>
    private static SessionTiming RestartSessionTiming { get; } =
        new(RestartSessionTimeToLive, RestartSessionLongestEnd);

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
    /// leader. On a cluster whose fault restarts its leader, the target also times the sessions that a test lets end.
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
            ? LoadedRequestTimeout
            : EtcdFaultSupport.FaultRequestTimeout;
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
        var sessionTiming = fault is { RestartsLeader: true } ? RestartSessionTiming : null;

        return new ConformanceTarget(provider)
        {
            AdvanceClock = WaitAsync,
            DropConnections = drop,
            SessionTiming = sessionTiming,
        };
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

        _ = await EtcdFaultSupport.RunThenRepairAsync(
            token => cluster.WaitForLeaderAsync(leader, token),
            token => cluster.UnpauseAsync(leader, token),
            cancellationToken
        );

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

        _ = await EtcdFaultSupport.RunThenRepairAsync(
            token => cluster.WaitForLeaderAsync(leader, token),
            token => cluster.StartAgainAsync(leader, token),
            cancellationToken
        );

        _ = await cluster.WaitForLeaderAsync(EtcdCluster.NoMember, cancellationToken);
    }

    private static ValueTask WaitAsync(TimeSpan duration, CancellationToken cancellationToken)
    {
        var delay = Task.Delay(duration, cancellationToken);
        return new ValueTask(delay);
    }
}
