// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;

namespace NCode.Coordination.Etcd.Tests;

/// <summary>
/// Proves what an etcd provider keeps when its cluster's leader fails over or a member is cut off from the others, each
/// test on a cluster of its own.
/// </summary>
public sealed class EtcdProviderFailoverTests
{
    /// <summary>
    /// The number of members of each test's cluster.
    /// </summary>
    private const int MemberCount = 3;

    /// <summary>
    /// The index of the member that a test cuts off from the others.
    /// </summary>
    private const int CutOff = 0;

    /// <summary>
    /// Gets the duration of <see cref="Lifetime"/>, 15 seconds: longer than a failover and a request that times out.
    /// </summary>
    private static TimeSpan LifetimeDuration { get; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Gets the time to live of the session and of the grant that a test opens before the failover.
    /// </summary>
    private static TimeToLive Lifetime { get; } = new(LifetimeDuration);

    #region KeepAliveAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task KeepAliveAsync_AfterTheLeaderFailsOver_RenewsTheSessionAndKeepsItsGrants(
        string release
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var image = EtcdImages.Of(release);
        await using var cluster = await EtcdCluster.StartAsync(
            image,
            MemberCount,
            cancellationToken
        );
        var leader = await cluster.WaitForLeaderAsync(EtcdCluster.NoMember, cancellationToken);
        var endpoints = EtcdFaultSupport.EndpointsFrom(cluster, leader);
        await using var provider = await EtcdFaultSupport.CreateProviderAsync(
            endpoints,
            EtcdProfiles.Cluster,
            EtcdFaultSupport.FaultRequestTimeout,
            cancellationToken
        );
        var sessions = EtcdFaultSupport.GetService<ISessionService>(provider);
        var leases = EtcdFaultSupport.GetService<ILeaseService>(provider);
        var keyspace = EtcdFaultSupport.CreateKeyspace();
        var session = await sessions.OpenAsync(keyspace, Lifetime, null, cancellationToken);
        var boundKey = keyspace.CreateKey("bound");
        var timedKey = keyspace.CreateKey("timed");
        var boundTerms = LeaseTerms.ForSession(session.Id);
        var timedTerms = LeaseTerms.ForTimeToLive(Lifetime);
        var bound = await leases.TryAcquireAsync(boundKey, boundTerms, null, cancellationToken);
        var timed = await leases.TryAcquireAsync(timedKey, timedTerms, null, cancellationToken);
        var boundGrant = Assert.IsType<LeaseGrant>(bound.Grant);
        var timedGrant = Assert.IsType<LeaseGrant>(timed.Grant);

        await cluster.PauseAsync(leader, cancellationToken);
        var (renewed, timedRenewed, again) = await EtcdFaultSupport.RunThenRepairAsync(
            async token =>
            {
                _ = await cluster.WaitForLeaderAsync(leader, token);
                var renewal = await EtcdFaultSupport.WaitUntilAnsweredAsync(
                    inner => sessions.KeepAliveAsync(session.Id, null, inner),
                    token
                );
                var timedRenewal = await EtcdFaultSupport.WaitUntilAnsweredAsync(
                    inner => leases.RenewAsync(timedGrant, Lifetime, null, inner),
                    token
                );
                var acquired = await EtcdFaultSupport.WaitUntilAnsweredAsync(
                    inner => leases.TryAcquireAsync(boundKey, boundTerms, null, inner),
                    token
                );
                return (renewal, timedRenewal, acquired);
            },
            token => cluster.UnpauseAsync(leader, token),
            cancellationToken
        );

        Assert.True(renewed.IsRenewed);
        Assert.True(timedRenewed);
        var againGrant = Assert.IsType<LeaseGrant>(again.Grant);
        Assert.Equal(boundGrant.FencingToken, againGrant.FencingToken);
        Assert.Equal(boundGrant.Owner, againGrant.Owner);
    }

    #endregion

    #region ReadAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task ReadAsync_OnAMemberCutOffFromTheOthers_FailsAsUnavailableAndWritesFailUnknownUntilThePeersResume(
        string release
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var image = EtcdImages.Of(release);
        await using var cluster = await EtcdCluster.StartAsync(
            image,
            MemberCount,
            cancellationToken
        );
        var endpoint = cluster.EndpointOf(CutOff);
        await using var provider = await EtcdFaultSupport.CreateProviderAsync(
            [endpoint],
            EtcdProfiles.Cluster,
            EtcdSettings.DefaultRequestTimeout,
            cancellationToken
        );
        var records = EtcdFaultSupport.GetService<IRecordService>(provider);
        var keyspace = EtcdFaultSupport.CreateKeyspace();
        var key = keyspace.CreateKey("before");
        var lateKey = keyspace.CreateKey("late");
        var value = "v"u8.ToArray();
        await records.CreateAsync(key, value, RecordLifetime.Persistent, null, cancellationToken);

        await cluster.PauseAsync(1, cancellationToken);
        await cluster.PauseAsync(2, cancellationToken);
        var (readFailure, writeFailure) = await EtcdFaultSupport.RunThenRepairAsync(
            async token =>
            {
                var reading = records.ReadAsync(key, null, token).AsTask();
                var writing = records
                    .CreateAsync(lateKey, value, RecordLifetime.Persistent, null, token)
                    .AsTask();
                var read = await Assert.ThrowsAsync<CoordinationException>(() => reading);
                var write = await Assert.ThrowsAsync<CoordinationException>(() => writing);
                return (read, write);
            },
            async token =>
            {
                await cluster.UnpauseAsync(1, token);
                await cluster.UnpauseAsync(2, token);
            },
            cancellationToken
        );

        var stored = await EtcdFaultSupport.WaitUntilAnsweredAsync(
            token => records.ReadAsync(key, null, token),
            cancellationToken
        );
        Assert.Equal(CoordinationErrorCodes.Unavailable, readFailure.Code);
        Assert.False(readFailure.OutcomeUnknown);
        Assert.Equal(CoordinationErrorCodes.Unavailable, writeFailure.Code);
        Assert.True(writeFailure.OutcomeUnknown);
        Assert.NotNull(stored);
    }

    #endregion
}
