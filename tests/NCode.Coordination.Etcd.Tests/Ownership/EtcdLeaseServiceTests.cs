// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;

namespace NCode.Coordination.Etcd.Ownership.Tests;

public sealed class EtcdLeaseServiceTests : IDisposable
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

    private static LeaseGrant CreateGrant()
    {
        var resource = Keyspace.CreateKey("resource");
        var fencingToken = new FencingToken(7);
        var owner = new OwnerToken("o1");
        var terms = LeaseTerms.ForTimeToLive(TimeToLive);

        return new LeaseGrant(resource, fencingToken, owner, terms);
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

    private EtcdLeaseService CreateService()
    {
        var grants = CreateGrants();
        var keys = CreateKeys();
        var tokens = new EtcdRandomTokens();
        var polling = CreatePolling();

        return new EtcdLeaseService(grants, keys, tokens, polling);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullGrants_Throws()
    {
        var keys = CreateKeys();
        var tokens = new EtcdRandomTokens();
        var polling = CreatePolling();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdLeaseService(null!, keys, tokens, polling)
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
            new EtcdLeaseService(grants, null!, tokens, polling)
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
            new EtcdLeaseService(grants, keys, null!, polling)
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
            new EtcdLeaseService(grants, keys, tokens, null!)
        );

        Assert.Equal("polling", exception.ParamName);
    }

    #endregion

    #region TryAcquireAsync Tests

    [Fact]
    public async Task TryAcquireAsync_NullResource_Throws()
    {
        var service = CreateService();
        var terms = LeaseTerms.ForTimeToLive(TimeToLive);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .TryAcquireAsync(null!, terms, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("resource", exception.ParamName);
    }

    [Fact]
    public async Task TryAcquireAsync_NullTerms_Throws()
    {
        var service = CreateService();
        var resource = Keyspace.CreateKey("resource");

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .TryAcquireAsync(resource, null!, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("terms", exception.ParamName);
    }

    #endregion

    #region RenewAsync Tests

    [Fact]
    public async Task RenewAsync_NullGrant_Throws()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .RenewAsync(null!, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("grant", exception.ParamName);
    }

    [Fact]
    public async Task RenewAsync_NullTimeToLive_Throws()
    {
        var service = CreateService();
        var grant = CreateGrant();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.RenewAsync(grant, null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    #endregion

    #region ReleaseAsync Tests

    [Fact]
    public async Task ReleaseAsync_NullGrant_Throws()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.ReleaseAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("grant", exception.ParamName);
    }

    #endregion

    #region WaitForReleaseAsync Tests

    [Fact]
    public async Task WaitForReleaseAsync_NullResource_Throws()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.WaitForReleaseAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("resource", exception.ParamName);
    }

    #endregion

    #region ThrowIfBoundToSession Tests

    [Fact]
    public void ThrowIfBoundToSession_TermsOfASession_ThrowsForTheParameter()
    {
        var session = new SessionId(Keyspace, "00000000000000ab");
        var terms = LeaseTerms.ForSession(session);

        var exception = Assert.Throws<ArgumentException>(() =>
            EtcdLeaseService.ThrowIfBoundToSession(terms, "grant")
        );

        Assert.Equal("grant", exception.ParamName);
        Assert.StartsWith(EtcdLeaseService.BoundToSessionMessage, exception.Message);
    }

    #endregion
}
