// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Sessions.Tests;

public sealed class ConsulSessionServiceTests : IDisposable
{
    private const string Id = "0ddbea7d-4e4a-8513-5874-b4f82890d678";

    private const string MarkerPath = $"ncode-coordination/prod/ttcell/_a/{Id}/";

    private const string CreatedBody = $$"""{"ID":"{{Id}}"}""";

    private const string LiveBody = $$"""[{"ID":"{{Id}}","TTL":"10s"}]""";

    private const string RaisedBody = $$"""[{"ID":"{{Id}}","TTL":"1m30s"}]""";

    private const string NoTimeToLiveBody = $$"""[{"ID":"{{Id}}"}]""";

    private const string GoneBody = "[]";

    private const string CreateRoute = "/v1/session/create";

    private const string DestroyRoute = $"/v1/session/destroy/{Id}";

    private const string RenewRoute = $"/v1/session/renew/{Id}";

    private const string InfoRoute = $"/v1/session/info/{Id}";

    private const string BlockingInfoRoute = $"/v1/session/info/{Id}?index=1&wait=50000ms";

    private const string ForeignIdMessage =
        "Consul created a session whose ID isn't a GUID as Consul writes one, so the session was not opened.";

    private const string MarkerRefusedMessage =
        "Consul refused the lock of the new session's marker key, so the session was not opened.";

    private const string NoTimeToLiveMessage =
        "Consul renewed the session but named no time to live that the provider reads.";

    private const string LockDelayMessage =
        "The extension 'consul.lock-delay' takes a whole number of milliseconds or seconds, such as 500ms or 15s, from 0 to 60 seconds.";

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static SessionId Session { get; } = new(Keyspace, Id);

    private static SessionId Foreign { get; } = new(Keyspace, "s1");

    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static TimeSpan Short { get; } = TimeSpan.FromMilliseconds(1_500);

    private static TimeSpan TenSeconds { get; } = TimeSpan.FromSeconds(10);

    private static TimeSpan NinetySeconds { get; } = TimeSpan.FromSeconds(90);

    private static TimeToLive TimeToLive { get; } = new(Short);

    private static TimeSpan OneDay { get; } = TimeSpan.FromDays(1);

    private static TimeToLive Longest { get; } = new(OneDay);

    private static ImmutableDictionary<string, string> NoExtensions { get; } =
        ImmutableDictionary<string, string>.Empty;

    private static OperationOptions WithLockDelay { get; } =
        new() { Extensions = NoExtensions.Add(ConsulCall.LockDelayExtension, "15s") };

    private static OperationOptions WithBadLockDelay { get; } =
        new() { Extensions = NoExtensions.Add(ConsulCall.LockDelayExtension, "61s") };

    private static OperationOptions WithExtension { get; } =
        new() { Extensions = NoExtensions.Add("consul.unknown", "on") };

    private static ConsulScriptedAnswer Created { get; } = ConsulScriptedAnswer.Ok(CreatedBody);

    private static ConsulScriptedAnswer Destroyed { get; } = ConsulScriptedAnswer.Ok("true");

    private static ConsulScriptedAnswer Failed { get; } =
        new(HttpStatusCode.InternalServerError, "failed");

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private static ConsulSessionCreateRequest CreateOf(ConsulScriptedRequest request)
    {
        var info = ConsulJsonContext.Default.ConsulSessionCreateRequest;

        return JsonSerializer.Deserialize(request.Body, info)
            ?? throw new InvalidOperationException("The request holds no session.");
    }

    private ConsulSessionService CreateService(ConsulScriptedHandler handler)
    {
        var time = new FakeTimeProvider(Start);
        var store = ConsulScriptedServers.CreateStore(Scope, handler, time);

        return new ConsulSessionService(store);
    }

    private async ValueTask<ConsulSessionCreateRequest> OpenedAsync(
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        var handler = new ConsulScriptedHandler(Created, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.OpenAsync(Keyspace, TimeToLive, options, cancellationToken);

        var request = handler.Requests[0];
        Assert.Equal(CreateRoute, request.Target);
        return CreateOf(request);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullStore_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new ConsulSessionService(null!));

        Assert.Equal("store", exception.ParamName);
    }

    #endregion

    #region OpenAsync Tests

    [Fact]
    public async Task OpenAsync_NullKeyspace_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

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
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.OpenAsync(Keyspace, null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    [Fact]
    public async Task OpenAsync_LockDelayConsulDoesNotTake_ThrowsForTheOptions()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service
                .OpenAsync(
                    Keyspace,
                    TimeToLive,
                    WithBadLockDelay,
                    TestContext.Current.CancellationToken
                )
                .AsTask()
        );

        Assert.Equal("options", exception.ParamName);
    }

    [Fact]
    public async Task OpenAsync_LockDelayConsulDoesNotTake_ThrowsTheLockDelayMessage()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service
                .OpenAsync(
                    Keyspace,
                    TimeToLive,
                    WithBadLockDelay,
                    TestContext.Current.CancellationToken
                )
                .AsTask()
        );

        Assert.StartsWith(LockDelayMessage, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenAsync_OptionsWithAnotherExtension_ThrowsUnsupportedWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .OpenAsync(
                    Keyspace,
                    TimeToLive,
                    WithExtension,
                    TestContext.Current.CancellationToken
                )
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(86_400_001)]
    [InlineData(86_401_000)]
    [InlineData(172_800_000)]
    public async Task OpenAsync_TimeToLiveAboveConsulsLongest_ThrowsLimitExceededWithoutARequest(
        long milliseconds
    )
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);
        var duration = TimeSpan.FromMilliseconds(milliseconds);
        var timeToLive = new TimeToLive(duration);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .OpenAsync(Keyspace, timeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task OpenAsync_TimeToLiveOfConsulsLongest_CreatesTheSessionWithIt()
    {
        var handler = new ConsulScriptedHandler(Created, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.OpenAsync(Keyspace, Longest, null, TestContext.Current.CancellationToken);

        var request = handler.Requests[0];
        var create = CreateOf(request);
        Assert.Equal("86400s", create.Ttl);
    }

    [Fact]
    public async Task OpenAsync_MarkerLocked_ReturnsTheSessionInItsKeyspace()
    {
        var handler = new ConsulScriptedHandler(Created, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        var grant = await service.OpenAsync(
            Keyspace,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(Session, grant.Id);
    }

    [Fact]
    public async Task OpenAsync_MarkerLocked_GrantsTheTimeToLiveRoundedUpToTenSeconds()
    {
        var handler = new ConsulScriptedHandler(Created, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        var grant = await service.OpenAsync(
            Keyspace,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(TenSeconds, grant.TimeToLive.Duration);
    }

    [Fact]
    public async Task OpenAsync_Always_NamesTheSession()
    {
        var create = await OpenedAsync(null, TestContext.Current.CancellationToken);

        Assert.Equal(ConsulSessionService.SessionName, create.Name);
    }

    [Fact]
    public async Task OpenAsync_TimeToLive_CreatesTheSessionWithItsWholeSecondsOfAtLeastTen()
    {
        var create = await OpenedAsync(null, TestContext.Current.CancellationToken);

        Assert.Equal("10s", create.Ttl);
    }

    [Fact]
    public async Task OpenAsync_Always_CreatesTheSessionWithTheDeleteBehavior()
    {
        var create = await OpenedAsync(null, TestContext.Current.CancellationToken);

        Assert.Equal(ConsulSessionCreateRequest.DeleteBehavior, create.Behavior);
    }

    [Fact]
    public async Task OpenAsync_Always_CreatesTheSessionWithAnEmptyListOfHealthChecks()
    {
        var create = await OpenedAsync(null, TestContext.Current.CancellationToken);

        Assert.NotNull(create.NodeChecks);
        Assert.Empty(create.NodeChecks);
    }

    [Fact]
    public async Task OpenAsync_NoOptions_CreatesTheSessionWithoutALockDelay()
    {
        var create = await OpenedAsync(null, TestContext.Current.CancellationToken);

        Assert.Equal(ConsulSessionCreateRequest.NoLockDelay, create.LockDelay);
    }

    [Fact]
    public async Task OpenAsync_LockDelayExtension_CreatesTheSessionWithItsMilliseconds()
    {
        var create = await OpenedAsync(WithLockDelay, TestContext.Current.CancellationToken);

        Assert.Equal("15000ms", create.LockDelay);
    }

    [Fact]
    public async Task OpenAsync_SessionCreated_LocksTheMarkerKeyWithTheSession()
    {
        var handler = new ConsulScriptedHandler(Created, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.OpenAsync(Keyspace, TimeToLive, null, TestContext.Current.CancellationToken);

        var requests = handler.Requests;
        Assert.Equal(2, requests.Count);
        var operations = requests[1].KvOperations();
        var operation = Assert.Single(operations);
        Assert.Equal(ConsulTxnKv.Verbs.Lock, operation.Verb);
        Assert.Equal(MarkerPath, operation.Key);
        Assert.Equal(Id, operation.Session);
    }

    [Fact]
    public async Task OpenAsync_CreatedSessionWithAnIdConsulDoesNotWrite_ThrowsUnavailableNotAppliedWithTheForeignIdMessage()
    {
        var foreign = ConsulScriptedAnswer.Ok("""{"ID":"s1"}""");
        var handler = new ConsulScriptedHandler(foreign);
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .OpenAsync(Keyspace, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(ForeignIdMessage, exception.Message);
    }

    [Fact]
    public async Task OpenAsync_CreatedSessionWithAnIdConsulDoesNotWrite_SendsNothingMore()
    {
        var foreign = ConsulScriptedAnswer.Ok("""{"ID":"s1"}""");
        var handler = new ConsulScriptedHandler(foreign);
        var service = CreateService(handler);

        await Record.ExceptionAsync(() =>
            service
                .OpenAsync(Keyspace, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task OpenAsync_MarkerRefused_ThrowsUnavailableNotAppliedWithTheMarkerRefusedMessage()
    {
        var refused = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(
            Created,
            refused,
            ConsulScriptedAnswer.NotFound,
            Destroyed
        );
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .OpenAsync(Keyspace, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(MarkerRefusedMessage, exception.Message);
    }

    [Fact]
    public async Task OpenAsync_MarkerRefused_DestroysTheSession()
    {
        var refused = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(
            Created,
            refused,
            ConsulScriptedAnswer.NotFound,
            Destroyed
        );
        var service = CreateService(handler);

        await Record.ExceptionAsync(() =>
            service
                .OpenAsync(Keyspace, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        var requests = handler.Requests;
        Assert.Equal(4, requests.Count);
        Assert.Equal(DestroyRoute, requests[3].Target);
    }

    [Fact]
    public async Task OpenAsync_MarkerRefusedAndTheDestructionFailed_ThrowsTheMarkerRefusedMessage()
    {
        var refused = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(
            Created,
            refused,
            ConsulScriptedAnswer.NotFound,
            Failed
        );
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .OpenAsync(Keyspace, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(MarkerRefusedMessage, exception.Message);
    }

    [Fact]
    public async Task OpenAsync_LockOfTheMarkerFailed_ThrowsTheFailure()
    {
        var handler = new ConsulScriptedHandler(Created, Failed, Destroyed);
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .OpenAsync(Keyspace, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task OpenAsync_LockOfTheMarkerFailed_DestroysTheSession()
    {
        var handler = new ConsulScriptedHandler(Created, Failed, Destroyed);
        var service = CreateService(handler);

        await Record.ExceptionAsync(() =>
            service
                .OpenAsync(Keyspace, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        var requests = handler.Requests;
        Assert.Equal(3, requests.Count);
        Assert.Equal(DestroyRoute, requests[2].Target);
    }

    #endregion

    #region KeepAliveAsync Tests

    [Fact]
    public async Task KeepAliveAsync_NullSession_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.KeepAliveAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("session", exception.ParamName);
    }

    [Fact]
    public async Task KeepAliveAsync_OptionsWithAnExtension_ThrowsUnsupported()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .KeepAliveAsync(Session, WithLockDelay, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
    }

    [Fact]
    public async Task KeepAliveAsync_SessionTheProviderNeverIssued_ReturnsEndedWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var result = await service.KeepAliveAsync(
            Foreign,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(KeepAliveStatus.Ended, result.Status);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task KeepAliveAsync_LiveSession_ReturnsRenewedWithItsTimeToLive()
    {
        var live = ConsulScriptedAnswer.Ok(LiveBody);
        var handler = new ConsulScriptedHandler(live);
        var service = CreateService(handler);

        var result = await service.KeepAliveAsync(
            Session,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.True(result.IsRenewed);
        Assert.Equal(TenSeconds, result.TimeToLive.Duration);
    }

    [Fact]
    public async Task KeepAliveAsync_LiveSession_RenewsIt()
    {
        var live = ConsulScriptedAnswer.Ok(LiveBody);
        var handler = new ConsulScriptedHandler(live);
        var service = CreateService(handler);

        await service.KeepAliveAsync(Session, null, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Put, request.Method);
        Assert.Equal(RenewRoute, request.Target);
    }

    [Fact]
    public async Task KeepAliveAsync_TimeToLiveThatConsulRaised_ReturnsTheRaisedTimeToLive()
    {
        var raised = ConsulScriptedAnswer.Ok(RaisedBody);
        var handler = new ConsulScriptedHandler(raised);
        var service = CreateService(handler);

        var result = await service.KeepAliveAsync(
            Session,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(NinetySeconds, result.TimeToLive?.Duration);
    }

    [Fact]
    public async Task KeepAliveAsync_EndedSession_ReturnsEnded()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        var result = await service.KeepAliveAsync(
            Session,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(KeepAliveStatus.Ended, result.Status);
    }

    [Fact]
    public async Task KeepAliveAsync_RenewedWithoutATimeToLive_ThrowsUnavailableOutcomeUnknownWithTheNoTimeToLiveMessage()
    {
        var renewed = ConsulScriptedAnswer.Ok(NoTimeToLiveBody);
        var handler = new ConsulScriptedHandler(renewed);
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service.KeepAliveAsync(Session, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
        Assert.Equal(NoTimeToLiveMessage, exception.Message);
    }

    #endregion

    #region CloseAsync Tests

    [Fact]
    public async Task CloseAsync_NullSession_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.CloseAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("session", exception.ParamName);
    }

    [Fact]
    public async Task CloseAsync_OptionsWithAnExtension_ThrowsUnsupported()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .CloseAsync(Session, WithLockDelay, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
    }

    [Fact]
    public async Task CloseAsync_SessionTheProviderNeverIssued_SendsNothing()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        await service.CloseAsync(Foreign, null, TestContext.Current.CancellationToken);

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task CloseAsync_Session_DestroysIt()
    {
        var handler = new ConsulScriptedHandler(Destroyed);
        var service = CreateService(handler);

        await service.CloseAsync(Session, null, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Put, request.Method);
        Assert.Equal(DestroyRoute, request.Target);
    }

    #endregion

    #region WaitForEndAsync Tests

    [Fact]
    public async Task WaitForEndAsync_NullSession_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.WaitForEndAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("session", exception.ParamName);
    }

    [Fact]
    public async Task WaitForEndAsync_OptionsWithAnExtension_ThrowsUnsupported()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .WaitForEndAsync(Session, WithLockDelay, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
    }

    [Fact]
    public async Task WaitForEndAsync_SessionTheProviderNeverIssued_CompletesWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        await service.WaitForEndAsync(Foreign, null, TestContext.Current.CancellationToken);

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task WaitForEndAsync_EndedSession_CompletesAfterOneReadThatDoesNotBlock()
    {
        var gone = ConsulScriptedAnswer.Ok(GoneBody);
        var handler = new ConsulScriptedHandler(gone);
        var service = CreateService(handler);

        await service.WaitForEndAsync(Session, null, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(InfoRoute, request.Target);
    }

    [Fact]
    public async Task WaitForEndAsync_LiveSession_ReadsItAgainInABlockingReadUntilItIsGone()
    {
        var live = ConsulScriptedAnswer.Ok(LiveBody);
        var gone = ConsulScriptedAnswer.Ok(GoneBody);
        var handler = new ConsulScriptedHandler(live, gone);
        var service = CreateService(handler);

        await service.WaitForEndAsync(Session, null, TestContext.Current.CancellationToken);

        var requests = handler.Requests;
        Assert.Equal(2, requests.Count);
        Assert.Equal(BlockingInfoRoute, requests[1].Target);
    }

    #endregion
}
