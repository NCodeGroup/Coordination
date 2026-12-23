// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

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
// A target drops only its own provider's connections, since every test shares the servers (ADR-1058).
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
}
