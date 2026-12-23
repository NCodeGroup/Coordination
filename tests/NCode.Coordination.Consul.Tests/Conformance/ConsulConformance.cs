// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Testing;

namespace NCode.Coordination.Consul.Tests.Conformance;

// Consul keeps no expiry of its own but a session's: the provider measures each deadline on its host's clock, so a
// target's clock is a fake one that the test moves without waiting, while Consul ends a session on its own clock, at
// least 10 seconds and up to twice its time to live after its last renewal, so the tests that let a session end wait
// in real time (ADR-1042 rule 10). The targets turn the sweep off and write under a prefix of their own, so that no
// sweep, a target's or another test's, deletes a key that a fake clock still holds live.
// A target drops only its own provider's connections, since every test shares the servers; a fault target's drop also
// pauses or restarts the leader of a cluster that its collection of test classes owns, while its provider calls a
// follower (ADR-1058).
internal static class ConsulConformance
{
    /// <summary>
    /// The prefix of every key that a target writes, under the prefix that the token of the server with ACLs may write.
    /// </summary>
    public const string KeyPrefix = ConsulTestScope.KeyPrefix + "conformance/";

    /// <summary>
    /// Gets the instant at which each target's clock starts.
    /// </summary>
    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Gets the shortest time to live of a Consul session, 10 seconds.
    /// </summary>
    private static TimeSpan SessionDuration { get; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets the longest that Consul takes to end a session of 10 seconds after its last renewal: twice its time to
    /// live, and 5 seconds for the leader's timer and the deletion of what the session holds.
    /// </summary>
    private static TimeSpan SessionLongestEnd { get; } = TimeSpan.FromSeconds(25);

    /// <summary>
    /// Gets the shortest time to live of a Consul session.
    /// </summary>
    private static TimeToLive SessionTimeToLive { get; } = new(SessionDuration);

    /// <summary>
    /// Gets how Consul times the sessions that it ends.
    /// </summary>
    private static SessionTiming SessionTiming { get; } = new(SessionTimeToLive, SessionLongestEnd);

    /// <summary>
    /// Creates the target of one conformance test on the server with ACLs of a release, under the single-server
    /// profile.
    /// </summary>
    /// <param name="servers">The servers that the test run started.</param>
    /// <param name="release">
    /// The release, <see cref="ConsulImages.Release21"/> or <see cref="ConsulImages.Release20"/>.
    /// </param>
    /// <param name="cancellationToken">The token that cancels the creation.</param>
    /// <returns>The target of the test.</returns>
    public static ValueTask<ConformanceTarget> CreateSingleTargetAsync(
        ConsulServers servers,
        string release,
        CancellationToken cancellationToken
    )
    {
        Assert.SkipUnless(ConsulServers.Enabled, ConsulServers.SkipMessage);

        var single = servers.Single(release);
        var settings = new ConsulSettings(single.Address, KeyPrefix)
        {
            Token = ConsulCluster.Token,
            SweepInterval = Timeout.InfiniteTimeSpan,
        };

        var connections = new ConsulConnections();

        return CreateTargetAsync(
            settings,
            ConsulProfiles.SingleServer,
            connections,
            cancellationToken
        );
    }

    /// <summary>
    /// Creates the target of one conformance test on the cluster of three servers of a release, under the cluster
    /// profile.
    /// </summary>
    /// <param name="servers">The servers that the test run started.</param>
    /// <param name="release">
    /// The release, <see cref="ConsulImages.Release21"/> or <see cref="ConsulImages.Release20"/>.
    /// </param>
    /// <param name="cancellationToken">The token that cancels the creation.</param>
    /// <returns>The target of the test.</returns>
    public static ValueTask<ConformanceTarget> CreateClusterTargetAsync(
        ConsulServers servers,
        string release,
        CancellationToken cancellationToken
    )
    {
        Assert.SkipUnless(ConsulServers.Enabled, ConsulServers.SkipMessage);

        var cluster = servers.Cluster(release);
        var settings = new ConsulSettings(cluster.Address, KeyPrefix)
        {
            SweepInterval = Timeout.InfiniteTimeSpan,
        };

        var connections = new ConsulConnections();

        return CreateTargetAsync(settings, ConsulProfiles.Cluster, connections, cancellationToken);
    }

    /// <summary>
    /// Creates the target of one conformance test on the cluster of three servers that its test classes own, whose
    /// provider calls a follower and whose drop also pauses or restarts the cluster's leader, once the servers agree on
    /// a leader, and again while the probe finds the cluster unavailable, as a leader that changes just after the
    /// servers agree on it makes it.
    /// </summary>
    /// <param name="fault">The cluster that the test classes own.</param>
    /// <param name="cancellationToken">The token that cancels the creation.</param>
    /// <returns>The target of the test.</returns>
    public static async ValueTask<ConformanceTarget> CreateFaultTargetAsync(
        ConsulFaultCluster fault,
        CancellationToken cancellationToken
    )
    {
        Assert.SkipUnless(ConsulServers.Enabled, ConsulServers.SkipMessage);

        var cluster = fault.Cluster;
        var leader = await cluster.WaitForLeaderAsync(ConsulCluster.NoServer, cancellationToken);
        var follower = ConsulFaultSupport.FollowerOf(leader, cluster.Servers.Length);
        var address = cluster.AddressOf(follower);
        var settings = new ConsulSettings(address, KeyPrefix)
        {
            SweepInterval = Timeout.InfiniteTimeSpan,
        };
        var connections = new ConsulConnections
        {
            Route = () => EndPointOf(cluster, follower),
            Fault = (held, token) => InjectFaultAsync(fault, held, token),
        };

        return await ConsulFaultSupport.WaitUntilAnsweredAsync(
            token => CreateTargetAsync(settings, ConsulProfiles.Cluster, connections, token),
            cancellationToken
        );
    }

    /// <summary>
    /// Creates a provider over connections of its own whose host's clock is a fake one, probes it as a host's start
    /// does, and wraps it in a target that moves that clock, drops those connections and names how Consul times its
    /// sessions.
    /// </summary>
    /// <param name="settings">The settings of the provider under test.</param>
    /// <param name="profile">The profile of the provider under test.</param>
    /// <param name="connections">The connections that the provider opens, which the target's drop drops.</param>
    /// <param name="cancellationToken">The token that cancels the creation.</param>
    /// <returns>The target of the test.</returns>
    private static async ValueTask<ConformanceTarget> CreateTargetAsync(
        ConsulSettings settings,
        ConsulProfile profile,
        ConsulConnections connections,
        CancellationToken cancellationToken
    )
    {
        var time = new FakeTimeProvider(Start);
        var host = new ConsulHostServices(NullLoggerFactory.Instance, time);
        var handler = connections.CreateHandler();
        var transport = ConsulTransport.Create(handler);
        var provider = new ConsulProvider(transport, profile, settings, host);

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
            AdvanceClock = (duration, _) =>
            {
                time.Advance(duration);
                return ValueTask.CompletedTask;
            },
            DropConnections = connections.DropAsync,
            SessionTiming = SessionTiming,
        };
    }

    /// <summary>
    /// Takes down the leader of the cluster that the test classes own, by a pause or a stop, while the drop holds the
    /// provider's new connections, then lets them open, waits until the other servers agree on another leader, brings
    /// the old leader back, and waits until every server agrees on a leader again.
    /// </summary>
    /// <param name="fault">The cluster whose leader the fault takes down.</param>
    /// <param name="connections">The connections of the provider under test, which the drop holds.</param>
    /// <param name="cancellationToken">The token that cancels the fault.</param>
    /// <returns>A task that completes when every server agrees on a leader again.</returns>
    private static async ValueTask InjectFaultAsync(
        ConsulFaultCluster fault,
        ConsulConnections connections,
        CancellationToken cancellationToken
    )
    {
        var cluster = fault.Cluster;
        int leader;
        try
        {
            leader = await cluster.WaitForLeaderAsync(ConsulCluster.NoServer, cancellationToken);
            await fault.TakeDownAsync(leader, cancellationToken);
        }
        finally
        {
            connections.Release();
        }

        // The wait is for the other servers to agree on another leader, not for which server leads.
        _ = await ConsulFaultSupport.RunThenRepairAsync(
            token => cluster.WaitForLeaderAsync(leader, token),
            token => fault.BringBackAsync(leader, token),
            cancellationToken
        );

        // The wait is for every server to agree on a leader again, not for which server leads.
        _ = await cluster.WaitForLeaderAsync(ConsulCluster.NoServer, cancellationToken);
    }

    /// <summary>
    /// Gets the endpoint of a server's HTTP API on the host now, which a start of the stopped server may have moved to
    /// another host port.
    /// </summary>
    /// <param name="cluster">The cluster.</param>
    /// <param name="index">The index of the server.</param>
    /// <returns>The endpoint.</returns>
    private static DnsEndPoint EndPointOf(ConsulCluster cluster, int index)
    {
        var address = cluster.AddressOf(index);

        return new DnsEndPoint(address.Host, address.Port);
    }
}
