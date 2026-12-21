// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Ownership;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;

namespace NCode.Coordination.Etcd.Elections.Tests;

public sealed class EtcdElectionServiceTests : IDisposable
{
    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static TimeSpan Duration { get; } = TimeSpan.FromSeconds(30);

    private static TimeToLive TimeToLive { get; } = new(Duration);

    private static EtcdKeys CreateKeys() => new(EtcdTestScope.KeyPrefix);

    private static EtcdPolling CreatePolling() => new(TimeProvider.System);

    private static EtcdConflicts CreateConflicts()
    {
        var start = new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);
        var time = new FakeTimeProvider(start);
        var jitter = new EtcdRandomJitter();

        return new EtcdConflicts(1, time, jitter);
    }

    private static Leadership CreateLeadership()
    {
        var role = Keyspace.CreateKey("role");
        var term = new FencingToken(7);
        var leader = new Leader(role, term, (byte[])[1]);
        var owner = new OwnerToken("o1");
        var terms = LeaseTerms.ForTimeToLive(TimeToLive);

        return new Leadership(leader, owner, terms);
    }

    private EtcdTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private EtcdGrants CreateGrants()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = CreateKeys();
        var conflicts = CreateConflicts();

        return new EtcdGrants(server, leases, keys, conflicts);
    }

    private EtcdElectionService CreateService()
    {
        var grants = CreateGrants();
        var keys = CreateKeys();
        var tokens = new EtcdRandomTokens();
        var polling = CreatePolling();

        return new EtcdElectionService(grants, keys, tokens, polling);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullGrants_Throws()
    {
        var keys = CreateKeys();
        var tokens = new EtcdRandomTokens();
        var polling = CreatePolling();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdElectionService(null!, keys, tokens, polling)
        );

        Assert.Equal("grants", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullKeys_Throws()
    {
        var grants = CreateGrants();
        var tokens = new EtcdRandomTokens();
        var polling = CreatePolling();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdElectionService(grants, null!, tokens, polling)
        );

        Assert.Equal("keys", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullTokens_Throws()
    {
        var grants = CreateGrants();
        var keys = CreateKeys();
        var polling = CreatePolling();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdElectionService(grants, keys, null!, polling)
        );

        Assert.Equal("tokens", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullPolling_Throws()
    {
        var grants = CreateGrants();
        var keys = CreateKeys();
        var tokens = new EtcdRandomTokens();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdElectionService(grants, keys, tokens, null!)
        );

        Assert.Equal("polling", exception.ParamName);
    }

    #endregion

    #region TryLeadAsync Tests

    [Fact]
    public async Task TryLeadAsync_NullRole_Throws()
    {
        var service = CreateService();
        var terms = LeaseTerms.ForTimeToLive(TimeToLive);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .TryLeadAsync(
                    null!,
                    (byte[])[1],
                    terms,
                    null,
                    TestContext.Current.CancellationToken
                )
                .AsTask()
        );

        Assert.Equal("role", exception.ParamName);
    }

    [Fact]
    public async Task TryLeadAsync_NullTerms_Throws()
    {
        var service = CreateService();
        var role = Keyspace.CreateKey("role");

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .TryLeadAsync(role, (byte[])[1], null!, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("terms", exception.ParamName);
    }

    #endregion

    #region RenewAsync Tests

    [Fact]
    public async Task RenewAsync_NullLeadership_Throws()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .RenewAsync(null!, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("leadership", exception.ParamName);
    }

    [Fact]
    public async Task RenewAsync_NullTimeToLive_Throws()
    {
        var service = CreateService();
        var leadership = CreateLeadership();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .RenewAsync(leadership, null!, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    #endregion

    #region ResignAsync Tests

    [Fact]
    public async Task ResignAsync_NullLeadership_Throws()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.ResignAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("leadership", exception.ParamName);
    }

    #endregion

    #region ReadAsync Tests

    [Fact]
    public async Task ReadAsync_NullRole_Throws()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.ReadAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("role", exception.ParamName);
    }

    #endregion

    #region WatchAsync Tests

    [Fact]
    public void WatchAsync_NullRole_Throws()
    {
        var service = CreateService();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            service.WatchAsync(null!, null, TestContext.Current.CancellationToken)
        );

        Assert.Equal("role", exception.ParamName);
    }

    [Fact]
    public async Task WatchAsync_AReadOfTheSameTerm_DecodesNoValue()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var readable = Convert.ToBase64String("""{"v":1,"owner":"o1","data":"AQ=="}"""u8);
        var server = EtcdScriptedServers.Create(
            Scope,
            $$"""{"header":{"revision":"8"},"kvs":[{"key":"YQ==","value":"{{readable}}","create_revision":"7","mod_revision":"7","version":"1","lease":"171"}],"count":"1"}""",
            """{"header":{"revision":"9"},"kvs":[{"key":"YQ==","value":"AA==","create_revision":"7","mod_revision":"9","version":"2","lease":"171"}],"count":"1"}""",
            $$"""{"header":{"revision":"10"},"kvs":[{"key":"YQ==","value":"{{readable}}","create_revision":"10","mod_revision":"10","version":"1","lease":"171"}],"count":"1"}"""
        );
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = CreateKeys();
        var conflicts = CreateConflicts();
        var grants = new EtcdGrants(server, leases, keys, conflicts);
        var tokens = new EtcdRandomTokens();
        var time = new EtcdImmediateTime();
        var polling = new EtcdPolling(time);
        var service = new EtcdElectionService(grants, keys, tokens, polling);
        var role = Keyspace.CreateKey("role");

        await using var views = service
            .WatchAsync(role, null, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);
        var started = await views.MoveNextAsync();
        var changed = await views.MoveNextAsync();

        Assert.True(started);
        Assert.True(changed);
        var leader = views.Current.Leader;
        Assert.NotNull(leader);
        Assert.Equal(10, leader.Term.Value);
    }

    #endregion
}
