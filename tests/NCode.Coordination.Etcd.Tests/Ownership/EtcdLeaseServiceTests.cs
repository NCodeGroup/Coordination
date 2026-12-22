// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;

namespace NCode.Coordination.Etcd.Ownership.Tests;

public sealed class EtcdLeaseServiceTests : IDisposable
{
    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static TimeSpan Duration { get; } = TimeSpan.FromSeconds(30);

    private static TimeToLive TimeToLive { get; } = new(Duration);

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

    private EtcdLeaseService CreateService()
    {
        var grants = Scope.CreateGrants();
        var keys = EtcdTestScope.CreateKeys();
        var tokens = new EtcdRandomTokens();
        var server = EtcdScriptedServers.Create(Scope);
        var watches = EtcdTestScope.CreateWatches(server);

        return new EtcdLeaseService(grants, keys, tokens, watches);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullGrants_Throws()
    {
        var keys = EtcdTestScope.CreateKeys();
        var tokens = new EtcdRandomTokens();
        var server = EtcdScriptedServers.Create(Scope);
        var watches = EtcdTestScope.CreateWatches(server);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdLeaseService(null!, keys, tokens, watches)
        );

        Assert.Equal("grants", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullKeys_Throws()
    {
        var grants = Scope.CreateGrants();
        var tokens = new EtcdRandomTokens();
        var server = EtcdScriptedServers.Create(Scope);
        var watches = EtcdTestScope.CreateWatches(server);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdLeaseService(grants, null!, tokens, watches)
        );

        Assert.Equal("keys", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullTokens_Throws()
    {
        var grants = Scope.CreateGrants();
        var keys = EtcdTestScope.CreateKeys();
        var server = EtcdScriptedServers.Create(Scope);
        var watches = EtcdTestScope.CreateWatches(server);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdLeaseService(grants, keys, null!, watches)
        );

        Assert.Equal("tokens", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullWatches_Throws()
    {
        var grants = Scope.CreateGrants();
        var keys = EtcdTestScope.CreateKeys();
        var tokens = new EtcdRandomTokens();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdLeaseService(grants, keys, tokens, null!)
        );

        Assert.Equal("watches", exception.ParamName);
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

    [Fact]
    public async Task WaitForReleaseAsync_NoKey_CompletesAfterOneReadWithoutAWatch()
    {
        var handler = new EtcdScriptedHandler("""{"header":{"revision":"4"}}""");
        var server = EtcdScriptedServers.Create(Scope, handler);
        var grants = Scope.CreateGrants();
        var keys = EtcdTestScope.CreateKeys();
        var tokens = new EtcdRandomTokens();
        var watches = EtcdTestScope.CreateWatches(server);
        var service = new EtcdLeaseService(grants, keys, tokens, watches);
        var resource = Keyspace.CreateKey("resource");

        await service.WaitForReleaseAsync(resource, null, TestContext.Current.CancellationToken);

        var uri = Assert.Single(handler.Uris);
        Assert.Equal("/v3/kv/range", uri?.AbsolutePath);
    }

    [Fact]
    public async Task WaitForReleaseAsync_AKeyThatEtcdDeletes_WatchesTheKeyUntilTheDeletion()
    {
        var watch =
            """{"result":{"header":{"revision":"4"},"created":true}}"""
            + "\n"
            + """{"result":{"header":{"revision":"5"},"events":[{"type":"DELETE","kv":{"key":"YQ==","mod_revision":"5"}}]}}"""
            + "\n";
        var handler = new EtcdScriptedHandler("""{"header":{"revision":"4"},"count":"1"}""", watch);
        var server = EtcdScriptedServers.Create(Scope, handler);
        var grants = Scope.CreateGrants();
        var keys = EtcdTestScope.CreateKeys();
        var tokens = new EtcdRandomTokens();
        var watches = EtcdTestScope.CreateWatches(server);
        var service = new EtcdLeaseService(grants, keys, tokens, watches);
        var resource = Keyspace.CreateKey("resource");

        await service.WaitForReleaseAsync(resource, null, TestContext.Current.CancellationToken);

        Assert.Collection(
            handler.Uris,
            uri => Assert.Equal("/v3/kv/range", uri?.AbsolutePath),
            uri => Assert.Equal("/v3/watch", uri?.AbsolutePath)
        );
        Assert.Contains("\"start_revision\":\"5\"", handler.Bodies[1], StringComparison.Ordinal);
    }

    #endregion
}
