// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;

namespace NCode.Coordination.Etcd.Ownership.Tests;

public sealed class EtcdSemaphoreServiceTests : IDisposable
{
    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static TimeSpan Duration { get; } = TimeSpan.FromSeconds(30);

    private static TimeToLive TimeToLive { get; } = new(Duration);

    private static SemaphoreGrant CreateGrant()
    {
        var resource = Keyspace.CreateKey("resource");
        var fencingToken = new FencingToken(7);
        var owner = new OwnerToken("o1");
        var terms = LeaseTerms.ForTimeToLive(TimeToLive);

        return new SemaphoreGrant(resource, 0, fencingToken, owner, terms);
    }

    private EtcdTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private EtcdSemaphoreService CreateService()
    {
        var grants = Scope.CreateGrants();
        var keys = EtcdTestScope.CreateKeys();
        var tokens = new EtcdRandomTokens();
        var polling = EtcdTestScope.CreatePolling();

        return new EtcdSemaphoreService(grants, keys, tokens, polling);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullGrants_Throws()
    {
        var keys = EtcdTestScope.CreateKeys();
        var tokens = new EtcdRandomTokens();
        var polling = EtcdTestScope.CreatePolling();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdSemaphoreService(null!, keys, tokens, polling)
        );

        Assert.Equal("grants", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullKeys_Throws()
    {
        var grants = Scope.CreateGrants();
        var tokens = new EtcdRandomTokens();
        var polling = EtcdTestScope.CreatePolling();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdSemaphoreService(grants, null!, tokens, polling)
        );

        Assert.Equal("keys", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullTokens_Throws()
    {
        var grants = Scope.CreateGrants();
        var keys = EtcdTestScope.CreateKeys();
        var polling = EtcdTestScope.CreatePolling();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdSemaphoreService(grants, keys, null!, polling)
        );

        Assert.Equal("tokens", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullPolling_Throws()
    {
        var grants = Scope.CreateGrants();
        var keys = EtcdTestScope.CreateKeys();
        var tokens = new EtcdRandomTokens();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdSemaphoreService(grants, keys, tokens, null!)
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
                .TryAcquireAsync(null!, 1, terms, null, TestContext.Current.CancellationToken)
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
                .TryAcquireAsync(resource, 1, null!, null, TestContext.Current.CancellationToken)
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
}
