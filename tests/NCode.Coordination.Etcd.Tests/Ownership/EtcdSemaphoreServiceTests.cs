// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using NCode.Coordination.Etcd.Leases;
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
        var server = EtcdScriptedServers.Create(Scope);
        var watches = EtcdTestScope.CreateWatches(server);

        return new EtcdSemaphoreService(grants, keys, tokens, watches);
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
            new EtcdSemaphoreService(null!, keys, tokens, watches)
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
            new EtcdSemaphoreService(grants, null!, tokens, watches)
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
            new EtcdSemaphoreService(grants, keys, null!, watches)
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
            new EtcdSemaphoreService(grants, keys, tokens, null!)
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

    [Fact]
    public async Task WaitForReleaseAsync_AFreeSlot_CompletesAfterOneReadWithoutAWatch()
    {
        var slot = Convert.ToBase64String("""{"v":1,"owner":"o1","slot":0,"capacity":2}"""u8);
        var handler = new EtcdScriptedHandler(
            $$"""{"header":{"revision":"4"},"kvs":[{"key":"YQ==","value":"{{slot}}","create_revision":"3","mod_revision":"3","version":"1","lease":"0"}],"count":"1"}"""
        );
        var server = EtcdScriptedServers.Create(Scope, handler);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = EtcdTestScope.CreateKeys();
        var conflicts = EtcdTestScope.CreateConflicts();
        var grants = new EtcdGrants(server, leases, keys, conflicts);
        var tokens = new EtcdRandomTokens();
        var watches = EtcdTestScope.CreateWatches(server);
        var service = new EtcdSemaphoreService(grants, keys, tokens, watches);
        var resource = Keyspace.CreateKey("resource");

        await service.WaitForReleaseAsync(resource, null, TestContext.Current.CancellationToken);

        var uri = Assert.Single(handler.Uris);
        Assert.Equal("/v3/kv/range", uri?.AbsolutePath);
    }

    [Fact]
    public async Task WaitForReleaseAsync_EverySlotHeldThenOneDeleted_WatchesTheSlotsUntilTheDeletion()
    {
        var slot = Convert.ToBase64String("""{"v":1,"owner":"o1","slot":0,"capacity":1}"""u8);
        var watch =
            """{"result":{"header":{"revision":"4"},"created":true}}"""
            + "\n"
            + """{"result":{"header":{"revision":"5"},"events":[{"type":"DELETE","kv":{"key":"YQ==","mod_revision":"5"}}]}}"""
            + "\n";
        var handler = new EtcdScriptedHandler(
            $$"""{"header":{"revision":"4"},"kvs":[{"key":"YQ==","value":"{{slot}}","create_revision":"3","mod_revision":"3","version":"1","lease":"0"}],"count":"1"}""",
            watch
        );
        var server = EtcdScriptedServers.Create(Scope, handler);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = EtcdTestScope.CreateKeys();
        var conflicts = EtcdTestScope.CreateConflicts();
        var grants = new EtcdGrants(server, leases, keys, conflicts);
        var tokens = new EtcdRandomTokens();
        var watches = EtcdTestScope.CreateWatches(server);
        var service = new EtcdSemaphoreService(grants, keys, tokens, watches);
        var resource = Keyspace.CreateKey("resource");

        await service.WaitForReleaseAsync(resource, null, TestContext.Current.CancellationToken);

        Assert.Collection(
            handler.Uris,
            uri => Assert.Equal("/v3/kv/range", uri?.AbsolutePath),
            uri => Assert.Equal("/v3/watch", uri?.AbsolutePath)
        );
        var read = JsonElement.Parse(handler.Bodies[0]);
        var created = JsonElement.Parse(handler.Bodies[1]).GetProperty("create_request");
        var readKey = read.GetProperty("key").GetString();
        var readEnd = read.GetProperty("range_end").GetString();
        var watchKey = created.GetProperty("key").GetString();
        var watchEnd = created.GetProperty("range_end").GetString();
        Assert.Equal(readKey, watchKey);
        Assert.Equal(readEnd, watchEnd);
        Assert.Contains("\"start_revision\":\"5\"", handler.Bodies[1], StringComparison.Ordinal);
    }

    #endregion
}
