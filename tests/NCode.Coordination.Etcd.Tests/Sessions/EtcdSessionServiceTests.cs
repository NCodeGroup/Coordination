// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;

namespace NCode.Coordination.Etcd.Sessions.Tests;

public sealed class EtcdSessionServiceTests : IDisposable
{
    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static TimeSpan Duration { get; } = TimeSpan.FromSeconds(30);

    private static TimeToLive TimeToLive { get; } = new(Duration);

    private static SessionId Unissued { get; } = new(Keyspace, "session-1");

    private static EtcdKeys CreateKeys() => new(EtcdTestScope.KeyPrefix);

    private static EtcdPolling CreatePolling() => new(TimeProvider.System);

    private EtcdTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private EtcdSessionService CreateService(params IEnumerable<string> answers)
    {
        var server = EtcdScriptedServers.Create(Scope, answers);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = CreateKeys();
        var polling = CreatePolling();

        return new EtcdSessionService(server, leases, keys, polling);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullServer_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = CreateKeys();
        var polling = CreatePolling();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdSessionService(null!, leases, keys, polling)
        );

        Assert.Equal("server", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullLeases_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var keys = CreateKeys();
        var polling = CreatePolling();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdSessionService(server, null!, keys, polling)
        );

        Assert.Equal("leases", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullKeys_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var polling = CreatePolling();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdSessionService(server, leases, null!, polling)
        );

        Assert.Equal("keys", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullPolling_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdSessionService(server, leases, keys, null!)
        );

        Assert.Equal("polling", exception.ParamName);
    }

    #endregion

    #region OpenAsync Tests

    [Fact]
    public async Task OpenAsync_NullKeyspace_Throws()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .OpenAsync(null!, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("keyspace", exception.ParamName);
    }

    [Fact]
    public async Task OpenAsync_NullTimeToLive_Throws()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.OpenAsync(Keyspace, null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    [Fact]
    public async Task OpenAsync_MarkerExists_RevokesTheLeaseAndThrowsUnavailable()
    {
        var service = CreateService(
            """{"ID":"171","TTL":"30"}""",
            """{"header":{"revision":"5"},"succeeded":false}""",
            """{"header":{"revision":"6"}}"""
        );

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .OpenAsync(Keyspace, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdSessionService.MarkerTakenMessage, exception.Message);
    }

    #endregion

    #region KeepAliveAsync Tests

    [Fact]
    public async Task KeepAliveAsync_NullSession_Throws()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.KeepAliveAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("session", exception.ParamName);
    }

    [Fact]
    public async Task KeepAliveAsync_SessionTheProviderNeverIssued_ReturnsEndedWithoutARequest()
    {
        var service = CreateService();

        var result = await service.KeepAliveAsync(
            Unissued,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(KeepAliveStatus.Ended, result.Status);
    }

    #endregion

    #region CloseAsync Tests

    [Fact]
    public async Task CloseAsync_NullSession_Throws()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.CloseAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("session", exception.ParamName);
    }

    [Fact]
    public async Task CloseAsync_SessionTheProviderNeverIssued_SendsNothing()
    {
        var service = CreateService();

        await service.CloseAsync(Unissued, null, TestContext.Current.CancellationToken);
    }

    #endregion

    #region WaitForEndAsync Tests

    [Fact]
    public async Task WaitForEndAsync_NullSession_Throws()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.WaitForEndAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("session", exception.ParamName);
    }

    [Fact]
    public async Task WaitForEndAsync_SessionTheProviderNeverIssued_CompletesWithoutARequest()
    {
        var service = CreateService();

        await service.WaitForEndAsync(Unissued, null, TestContext.Current.CancellationToken);
    }

    #endregion
}
