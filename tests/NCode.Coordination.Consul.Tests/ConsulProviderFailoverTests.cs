// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Tests.Servers;

namespace NCode.Coordination.Consul.Tests;

/// <summary>
/// Proves what a Consul provider keeps when its cluster's leader fails over or a server is cut off from the others, on
/// a cluster of three servers per release that the class owns, each test bringing its servers back before the next.
/// </summary>
/// <param name="cluster21">The cluster of Consul 2.1 servers that the class owns.</param>
/// <param name="cluster20">The cluster of Consul 2.0 servers that the class owns.</param>
public sealed class ConsulProviderFailoverTests(
    ConsulFailoverCluster21 cluster21,
    ConsulFailoverCluster20 cluster20
) : IClassFixture<ConsulFailoverCluster21>, IClassFixture<ConsulFailoverCluster20>
{
    /// <summary>
    /// The index of the server that a test cuts off from the others.
    /// </summary>
    private const int CutOff = 0;

    /// <summary>
    /// The index of the first server that a test pauses to cut off <see cref="CutOff"/>.
    /// </summary>
    private const int FirstPeer = 1;

    /// <summary>
    /// The index of the second server that a test pauses to cut off <see cref="CutOff"/>.
    /// </summary>
    private const int SecondPeer = 2;

    /// <summary>
    /// The segment of the key of the record that a test writes before it cuts a server off.
    /// </summary>
    private const string BeforeSegment = "before";

    /// <summary>
    /// Gets the duration of <see cref="Lifetime"/>, 15 seconds: longer than a failover and a request that times out.
    /// </summary>
    private static TimeSpan LifetimeDuration { get; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Gets the time to live of the sessions and the grants that a test opens before the failover.
    /// </summary>
    private static TimeToLive Lifetime { get; } = new(LifetimeDuration);

    /// <summary>
    /// Gets the value of each record that a test writes.
    /// </summary>
    private static ReadOnlyMemory<byte> Value { get; } = "v"u8.ToArray();

    /// <summary>
    /// Creates a provider over the server that follows a leader, so that the provider outlives the leader's pause.
    /// </summary>
    /// <param name="cluster">The cluster.</param>
    /// <param name="leader">The index of the leader.</param>
    /// <param name="cancellationToken">The token that cancels the creation.</param>
    /// <returns>The probed provider, which the caller disposes.</returns>
    private static ValueTask<ConsulProvider> CreateFollowerProviderAsync(
        ConsulCluster cluster,
        int leader,
        CancellationToken cancellationToken
    )
    {
        var follower = ConsulFaultSupport.FollowerOf(leader, cluster.Servers.Length);
        var address = cluster.AddressOf(follower);

        return ConsulFaultSupport.CreateProviderAsync(
            address,
            ConsulProfiles.Cluster,
            cancellationToken
        );
    }

    /// <summary>
    /// Pauses the leader, waits until the other servers agree on another, makes a call until it answers, and resumes
    /// the old leader.
    /// </summary>
    /// <typeparam name="T">The type of the call's result.</typeparam>
    /// <param name="cluster">The cluster.</param>
    /// <param name="leader">The index of the leader.</param>
    /// <param name="call">The call to make once another server leads.</param>
    /// <param name="cancellationToken">The token that cancels the wait and the call.</param>
    /// <returns>The call's result.</returns>
    private static async ValueTask<T> AfterFailoverAsync<T>(
        ConsulCluster cluster,
        int leader,
        Func<CancellationToken, ValueTask<T>> call,
        CancellationToken cancellationToken
    )
    {
        await cluster.PauseAsync(leader, cancellationToken);
        return await ConsulFaultSupport.RunThenRepairAsync(
            async token =>
            {
                // The wait is for the other servers to agree on another leader, not for which server leads.
                _ = await cluster.WaitForLeaderAsync(leader, token);
                return await ConsulFaultSupport.WaitUntilAnsweredAsync(call, token);
            },
            token => cluster.UnpauseAsync(leader, token),
            cancellationToken
        );
    }

    /// <summary>
    /// Creates a provider over <see cref="CutOff"/> once the servers agree on a leader, and writes a record through it.
    /// </summary>
    /// <param name="cluster">The cluster.</param>
    /// <param name="key">The key of the record.</param>
    /// <param name="cancellationToken">The token that cancels the creation and the write.</param>
    /// <returns>The probed provider, which the caller disposes.</returns>
    private static async ValueTask<ConsulProvider> CreateCutOffProviderAsync(
        ConsulCluster cluster,
        CoordinationKey key,
        CancellationToken cancellationToken
    )
    {
        // The wait is for the servers to agree on a leader before the write, not for which server leads.
        _ = await cluster.WaitForLeaderAsync(ConsulCluster.NoServer, cancellationToken);
        var address = cluster.AddressOf(CutOff);
        var provider = await ConsulFaultSupport.CreateProviderAsync(
            address,
            ConsulProfiles.Cluster,
            cancellationToken
        );
        var records = ConsulFaultSupport.GetService<IRecordService>(provider);
        await records.CreateAsync(key, Value, RecordLifetime.Persistent, null, cancellationToken);

        return provider;
    }

    /// <summary>
    /// Pauses both peers of <see cref="CutOff"/>, makes a call that fails, and resumes them.
    /// </summary>
    /// <param name="cluster">The cluster.</param>
    /// <param name="call">The call to make while the server is cut off.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The call's failure.</returns>
    private static async ValueTask<CoordinationException> WhileCutOffAsync(
        ConsulCluster cluster,
        Func<CancellationToken, Task> call,
        CancellationToken cancellationToken
    )
    {
        await cluster.PauseAsync(FirstPeer, cancellationToken);
        await cluster.PauseAsync(SecondPeer, cancellationToken);
        return await ConsulFaultSupport.RunThenRepairAsync(
            async token => await Assert.ThrowsAsync<CoordinationException>(() => call(token)),
            async token =>
            {
                await cluster.UnpauseAsync(FirstPeer, token);
                await cluster.UnpauseAsync(SecondPeer, token);
            },
            cancellationToken
        );
    }

    /// <summary>
    /// Gets the cluster that the class owns for a release.
    /// </summary>
    /// <param name="release">
    /// The release, <see cref="ConsulImages.Release21"/> or <see cref="ConsulImages.Release20"/>.
    /// </param>
    /// <returns>The cluster.</returns>
    private ConsulCluster ClusterOf(string release) =>
        release == ConsulImages.Release21 ? cluster21.Cluster : cluster20.Cluster;

    #region KeepAliveAsync Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task KeepAliveAsync_AfterTheLeaderFailsOver_RenewsTheSession(string release)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var cluster = ClusterOf(release);
        var leader = await cluster.WaitForLeaderAsync(ConsulCluster.NoServer, cancellationToken);
        await using var provider = await CreateFollowerProviderAsync(
            cluster,
            leader,
            cancellationToken
        );
        var sessions = ConsulFaultSupport.GetService<ISessionService>(provider);
        var keyspace = ConsulFaultSupport.CreateKeyspace();
        var session = await sessions.OpenAsync(keyspace, Lifetime, null, cancellationToken);

        var renewal = await AfterFailoverAsync(
            cluster,
            leader,
            token => sessions.KeepAliveAsync(session.Id, null, token),
            cancellationToken
        );

        Assert.True(renewal.IsRenewed);
    }

    #endregion

    #region RenewAsync Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task RenewAsync_AfterTheLeaderFailsOver_RenewsTheTimedGrant(string release)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var cluster = ClusterOf(release);
        var leader = await cluster.WaitForLeaderAsync(ConsulCluster.NoServer, cancellationToken);
        await using var provider = await CreateFollowerProviderAsync(
            cluster,
            leader,
            cancellationToken
        );
        var leases = ConsulFaultSupport.GetService<ILeaseService>(provider);
        var keyspace = ConsulFaultSupport.CreateKeyspace();
        var key = keyspace.CreateKey("timed");
        var terms = LeaseTerms.ForTimeToLive(Lifetime);
        var acquired = await leases.TryAcquireAsync(key, terms, null, cancellationToken);
        var grant = Assert.IsType<LeaseGrant>(acquired.Grant);

        var renewed = await AfterFailoverAsync(
            cluster,
            leader,
            token => leases.RenewAsync(grant, Lifetime, null, token),
            cancellationToken
        );

        Assert.True(renewed);
    }

    #endregion

    #region TryAcquireAsync Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task TryAcquireAsync_AfterTheLeaderFailsOver_ReturnsTheGrantTheSessionHolds(
        string release
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var cluster = ClusterOf(release);
        var leader = await cluster.WaitForLeaderAsync(ConsulCluster.NoServer, cancellationToken);
        await using var provider = await CreateFollowerProviderAsync(
            cluster,
            leader,
            cancellationToken
        );
        var sessions = ConsulFaultSupport.GetService<ISessionService>(provider);
        var leases = ConsulFaultSupport.GetService<ILeaseService>(provider);
        var keyspace = ConsulFaultSupport.CreateKeyspace();
        var session = await sessions.OpenAsync(keyspace, Lifetime, null, cancellationToken);
        var key = keyspace.CreateKey("bound");
        var terms = LeaseTerms.ForSession(session.Id);
        var acquired = await leases.TryAcquireAsync(key, terms, null, cancellationToken);
        var grant = Assert.IsType<LeaseGrant>(acquired.Grant);

        var again = await AfterFailoverAsync(
            cluster,
            leader,
            token => leases.TryAcquireAsync(key, terms, null, token),
            cancellationToken
        );

        var againGrant = Assert.IsType<LeaseGrant>(again.Grant);
        Assert.Equal(grant.FencingToken, againGrant.FencingToken);
        Assert.Equal(grant.Owner, againGrant.Owner);
    }

    #endregion

    #region ReadAsync Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task ReadAsync_OnAServerCutOffFromTheOthers_FailsAsUnavailableWithItsOutcomeKnown(
        string release
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var cluster = ClusterOf(release);
        var keyspace = ConsulFaultSupport.CreateKeyspace();
        var key = keyspace.CreateKey(BeforeSegment);
        await using var provider = await CreateCutOffProviderAsync(cluster, key, cancellationToken);
        var records = ConsulFaultSupport.GetService<IRecordService>(provider);

        var failure = await WhileCutOffAsync(
            cluster,
            token => records.ReadAsync(key, null, token).AsTask(),
            cancellationToken
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, failure.Code);
        Assert.False(failure.OutcomeUnknown);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task ReadAsync_AfterTheCutOffServersPeersResume_FindsTheRecordWrittenBefore(
        string release
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var cluster = ClusterOf(release);
        var keyspace = ConsulFaultSupport.CreateKeyspace();
        var key = keyspace.CreateKey(BeforeSegment);
        await using var provider = await CreateCutOffProviderAsync(cluster, key, cancellationToken);
        var records = ConsulFaultSupport.GetService<IRecordService>(provider);
        _ = await WhileCutOffAsync(
            cluster,
            token => records.ReadAsync(key, null, token).AsTask(),
            cancellationToken
        );

        var stored = await ConsulFaultSupport.WaitUntilAnsweredAsync(
            token => records.ReadAsync(key, null, token),
            cancellationToken
        );

        Assert.NotNull(stored);
        var expected = Value.ToArray();
        var actual = stored.Value.ToArray();
        Assert.Equal(key, stored.Key);
        Assert.Equal(expected, actual);
    }

    #endregion

    #region CreateAsync Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task CreateAsync_OnAServerCutOffFromTheOthers_FailsAsUnavailableWithItsOutcomeUnknown(
        string release
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var cluster = ClusterOf(release);
        var keyspace = ConsulFaultSupport.CreateKeyspace();
        var key = keyspace.CreateKey(BeforeSegment);
        var lateKey = keyspace.CreateKey("late");
        await using var provider = await CreateCutOffProviderAsync(cluster, key, cancellationToken);
        var records = ConsulFaultSupport.GetService<IRecordService>(provider);

        var failure = await WhileCutOffAsync(
            cluster,
            token =>
                records
                    .CreateAsync(lateKey, Value, RecordLifetime.Persistent, null, token)
                    .AsTask(),
            cancellationToken
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, failure.Code);
        Assert.True(failure.OutcomeUnknown);
    }

    #endregion
}
