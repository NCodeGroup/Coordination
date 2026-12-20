// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Values;

namespace NCode.Coordination.Etcd.Sets.Tests;

public sealed class EtcdSetServiceTests : IDisposable
{
    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static TimeSpan Minute { get; } = TimeSpan.FromMinutes(1);

    private static TimeToLive TimeToLive { get; } = new(Minute);

    private static EtcdKeys CreateKeys() => new(EtcdTestScope.KeyPrefix);

    private static EtcdConflicts CreateConflicts()
    {
        var start = new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);
        var time = new FakeTimeProvider(start);
        var jitter = new EtcdRandomJitter();

        return new EtcdConflicts(1, time, jitter);
    }

    private EtcdTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private EtcdSetService CreateService(params IEnumerable<string> answers)
    {
        var server = EtcdScriptedServers.Create(Scope, answers);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = CreateKeys();
        var conflicts = CreateConflicts();

        return new EtcdSetService(server, leases, keys, conflicts);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullServer_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = CreateKeys();
        var conflicts = CreateConflicts();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdSetService(null!, leases, keys, conflicts)
        );

        Assert.Equal("server", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullLeases_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var keys = CreateKeys();
        var conflicts = CreateConflicts();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdSetService(server, null!, keys, conflicts)
        );

        Assert.Equal("leases", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullKeys_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var conflicts = CreateConflicts();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdSetService(server, leases, null!, conflicts)
        );

        Assert.Equal("keys", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullConflicts_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdSetService(server, leases, keys, null!)
        );

        Assert.Equal("conflicts", exception.ParamName);
    }

    #endregion

    #region AddAsync Tests

    [Fact]
    public async Task AddAsync_NullKey_Throws()
    {
        var service = CreateService();
        var member = KeySegment.FromString("m");

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .AddAsync(null!, member, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public async Task AddAsync_NullMember_Throws()
    {
        var service = CreateService();
        var key = Keyspace.CreateKey("set");

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .AddAsync(key, null!, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("member", exception.ParamName);
    }

    [Fact]
    public async Task AddAsync_NullTimeToLive_Throws()
    {
        var service = CreateService();
        var key = Keyspace.CreateKey("set");
        var member = KeySegment.FromString("m");

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .AddAsync(key, member, null!, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    [Fact]
    public async Task AddAsync_CountWithoutTheRevisionItReadAt_ThrowsUnavailable()
    {
        var service = CreateService("""{"count":"1"}""");
        var key = Keyspace.CreateKey("set");
        var member = KeySegment.FromString("m");

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .AddAsync(key, member, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdSetService.MissingRevisionMessage, exception.Message);
    }

    #endregion

    #region RemoveAsync Tests

    [Fact]
    public async Task RemoveAsync_NullKey_Throws()
    {
        var service = CreateService();
        var member = KeySegment.FromString("m");

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.RemoveAsync(null!, member, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public async Task RemoveAsync_NullMember_Throws()
    {
        var service = CreateService();
        var key = Keyspace.CreateKey("set");

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.RemoveAsync(key, null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("member", exception.ParamName);
    }

    #endregion

    #region ListAsync Tests

    [Fact]
    public async Task ListAsync_NullKey_Throws()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.ListAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public async Task ListAsync_ValueTheProviderDidNotWrite_ThrowsUnavailable()
    {
        const string notJson = "bm90IGpzb24=";
        var answer = $$"""{"kvs":[{"value":"{{notJson}}"}]}""";
        var service = CreateService(answer);
        var key = Keyspace.CreateKey("set");

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service.ListAsync(key, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdStates.UnreadableMessage, exception.Message);
    }

    #endregion

    #region ClearAsync Tests

    [Fact]
    public async Task ClearAsync_NullKey_Throws()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.ClearAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("key", exception.ParamName);
    }

    #endregion
}
