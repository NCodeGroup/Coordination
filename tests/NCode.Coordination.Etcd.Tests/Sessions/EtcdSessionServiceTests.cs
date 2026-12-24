// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Logging;
using NCode.Coordination.Etcd.Tests.Servers;

namespace NCode.Coordination.Etcd.Sessions.Tests;

public sealed class EtcdSessionServiceTests : IDisposable
{
    private const string LeaseGranted = """{"ID":"171","TTL":"30"}""";

    private const string MarkerTaken = """{"header":{"revision":"5"},"succeeded":false}""";

    private const string LeaseRevoked = """{"header":{"revision":"6"}}""";

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static TimeSpan Duration { get; } = TimeSpan.FromSeconds(30);

    private static TimeToLive TimeToLive { get; } = new(Duration);

    private static SessionId Unissued { get; } = new(Keyspace, "session-1");

    private FakeLogger<EtcdSessionService> Logger { get; } = new();

    private EtcdTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private EtcdSessionService CreateService(params IEnumerable<string> answers)
    {
        var handler = new EtcdScriptedHandler(answers);

        return CreateService(handler);
    }

    private EtcdSessionService CreateService(HttpMessageHandler handler)
    {
        var server = EtcdScriptedServers.Create(Scope, handler);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = EtcdTestScope.CreateKeys();
        var watches = EtcdTestScope.CreateWatches(server);

        return new EtcdSessionService(server, leases, keys, watches, Logger);
    }

    /// <summary>
    /// Creates a handler that grants the lease of a session, refuses its marker and fails the revoke of the lease.
    /// </summary>
    /// <returns>The handler.</returns>
    private static EtcdQueuedHandler AnswerARevokeThatFails()
    {
        var handler = new EtcdQueuedHandler();
        handler.Answer(HttpStatusCode.OK, LeaseGranted);
        handler.Answer(HttpStatusCode.OK, MarkerTaken);
        handler.Answer(HttpStatusCode.InternalServerError, "{}");

        return handler;
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullServer_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = EtcdTestScope.CreateKeys();
        var watches = EtcdTestScope.CreateWatches(server);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdSessionService(null!, leases, keys, watches, Logger)
        );

        Assert.Equal("server", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullLeases_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var keys = EtcdTestScope.CreateKeys();
        var watches = EtcdTestScope.CreateWatches(server);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdSessionService(server, null!, keys, watches, Logger)
        );

        Assert.Equal("leases", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullKeys_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var watches = EtcdTestScope.CreateWatches(server);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdSessionService(server, leases, null!, watches, Logger)
        );

        Assert.Equal("keys", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullWatches_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = EtcdTestScope.CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdSessionService(server, leases, keys, null!, Logger)
        );

        Assert.Equal("watches", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullLogger_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = EtcdTestScope.CreateKeys();
        var watches = EtcdTestScope.CreateWatches(server);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdSessionService(server, leases, keys, watches, null!)
        );

        Assert.Equal("logger", exception.ParamName);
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
        var service = CreateService(LeaseGranted, MarkerTaken, LeaseRevoked);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .OpenAsync(Keyspace, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdSessionService.MarkerTakenMessage, exception.Message);
        Assert.Equal(0, Logger.Collector.Count);
    }

    [Fact]
    public async Task OpenAsync_TheRevokeAfterAFailureFails_ThrowsTheFailureOfTheOpening()
    {
        var handler = AnswerARevokeThatFails();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .OpenAsync(Keyspace, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(EtcdSessionService.MarkerTakenMessage, exception.Message);
    }

    [Fact]
    public async Task OpenAsync_TheRevokeAfterAFailureFails_LogsAWarningWithTheFailureOfTheRevoke()
    {
        var handler = AnswerARevokeThatFails();
        var service = CreateService(handler);

        await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .OpenAsync(Keyspace, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        var records = Logger.Collector.GetSnapshot();
        var record = Assert.Single(records);
        Assert.Equal(EventIds.SessionLeaseRevokeFailed, record.Id.Id);
        Assert.Equal(LogLevel.Warning, record.Level);
        var logged = Assert.IsType<CoordinationException>(record.Exception);
        Assert.Equal(CoordinationErrorCodes.Unavailable, logged.Code);
        Assert.NotEqual(EtcdSessionService.MarkerTakenMessage, logged.Message);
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
        var handler = new EtcdScriptedHandler();
        var service = CreateService(handler);

        var result = await service.KeepAliveAsync(
            Unissued,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(KeepAliveStatus.Ended, result.Status);
        Assert.Empty(handler.Uris);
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
        var handler = new EtcdScriptedHandler();
        var service = CreateService(handler);

        await service.CloseAsync(Unissued, null, TestContext.Current.CancellationToken);

        Assert.Empty(handler.Uris);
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
        var handler = new EtcdScriptedHandler();
        var service = CreateService(handler);

        await service.WaitForEndAsync(Unissued, null, TestContext.Current.CancellationToken);

        Assert.Empty(handler.Uris);
    }

    [Fact]
    public async Task WaitForEndAsync_AMarkerThatEtcdDeletes_WatchesTheMarkerUntilTheDeletion()
    {
        var watch =
            """{"result":{"header":{"revision":"4"},"created":true}}"""
            + "\n"
            + """{"result":{"header":{"revision":"5"},"events":[{"type":"DELETE","kv":{"key":"YQ==","mod_revision":"5"}}]}}"""
            + "\n";
        var handler = new EtcdScriptedHandler("""{"header":{"revision":"4"},"count":"1"}""", watch);
        var service = CreateService(handler);
        var session = EtcdSessionIds.Create(Keyspace, 171);

        await service.WaitForEndAsync(session, null, TestContext.Current.CancellationToken);

        Assert.Collection(
            handler.Uris,
            uri => Assert.Equal("/v3/kv/range", uri?.AbsolutePath),
            uri => Assert.Equal("/v3/watch", uri?.AbsolutePath)
        );
        Assert.Contains("\"start_revision\":\"5\"", handler.Bodies[1], StringComparison.Ordinal);
    }

    #endregion
}
