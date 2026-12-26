// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Tests.Servers;

namespace NCode.Coordination.Consul.Tallies.Tests;

public sealed class ConsulTurnsTests : IDisposable
{
    private const string Id = "0ddbea7d-4e4a-8513-5874-b4f82890d678";

    private const string TurnPath = "ncode-coordination/prod/ttcell/_c/tc/turn/";

    private const string CreateRoute = "/v1/session/create";

    private const string DestroyRoute = $"/v1/session/destroy/{Id}";

    private const string TransactionRoute = "/v1/txn";

    private static TimeSpan LongTimeout { get; } = TimeSpan.FromMinutes(10);

    private static TimeSpan Wait { get; } = TimeSpan.FromSeconds(30);

    private static ConsulScriptedAnswer RolledBack { get; } = ConsulScriptedAnswer.RolledBack(0);

    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static ConsulScriptedAnswer Created { get; } =
        ConsulScriptedAnswer.Ok($$"""{"ID":"{{Id}}"}""");

    private static ConsulScriptedAnswer Destroyed { get; } = ConsulScriptedAnswer.Ok("true");

    private ConsulTestScope Scope { get; } = new();

    private FakeTimeProvider Time { get; } = new(Start);

    public void Dispose() => Scope.Dispose();

    private ConsulTurns CreateTurns(ConsulScriptedHandler handler, TimeSpan? requestTimeout = null)
    {
        var store = ConsulScriptedServers.CreateStore(
            Scope,
            handler,
            Time,
            ConsulScriptedServers.MaxAttempts,
            requestTimeout
        );

        return new ConsulTurns(store, Time, NullLogger<ConsulTurns>.Instance);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullStore_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulTurns(null!, Time, NullLogger<ConsulTurns>.Instance)
        );

        Assert.Equal("store", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullTime_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = ConsulScriptedServers.CreateStore(Scope, handler, Time);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulTurns(store, null!, NullLogger<ConsulTurns>.Instance)
        );

        Assert.Equal("time", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullLogger_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = ConsulScriptedServers.CreateStore(Scope, handler, Time);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulTurns(store, Time, null!)
        );

        Assert.Equal("logger", exception.ParamName);
    }

    #endregion

    #region TakeAsync Tests

    [Fact]
    public async Task TakeAsync_NullPath_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var turns = CreateTurns(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await turns.TakeAsync(null!, TestContext.Current.CancellationToken)
        );

        Assert.Equal("turnPath", exception.ParamName);
    }

    [Fact]
    public async Task TakeAsync_WhenTheKeyIsFree_CreatesASessionAndLocksTheKeyWithIt()
    {
        var handler = new ConsulScriptedHandler(Created, ConsulScriptedAnswer.Applied);
        var turns = CreateTurns(handler);

        var turn = await turns.TakeAsync(TurnPath, TestContext.Current.CancellationToken);

        Assert.Equal(CreateRoute, handler.Requests[0].Target);
        Assert.Equal(TransactionRoute, handler.Requests[1].Target);
        Assert.Contains(Id, handler.Requests[1].Body, StringComparison.Ordinal);
        Assert.Contains(TurnPath, handler.Requests[1].Body, StringComparison.Ordinal);
        Assert.NotNull(turn);
    }

    [Fact]
    public async Task TakeAsync_WhenAnotherSessionHoldsTheKey_TriesAgainUntilTheKeyIsFree()
    {
        var handler = new ConsulScriptedHandler(
            Created,
            RolledBack,
            ConsulScriptedAnswer.NotFound,
            RolledBack,
            ConsulScriptedAnswer.NotFound,
            ConsulScriptedAnswer.Applied
        );
        var turns = CreateTurns(handler);

        await turns.TakeAsync(TurnPath, TestContext.Current.CancellationToken);

        var transactions = handler.Requests.Count(request => request.Target == TransactionRoute);
        Assert.Equal(3, transactions);
    }

    [Fact]
    public async Task TakeAsync_WhenConsulAnswersAForeignSessionId_FailsAsUnavailable()
    {
        var foreign = ConsulScriptedAnswer.Ok("""{"ID":"not-a-guid"}""");
        var handler = new ConsulScriptedHandler(foreign);
        var turns = CreateTurns(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await turns.TakeAsync(TurnPath, TestContext.Current.CancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.Equal(ConsulTurns.ForeignIdMessage, exception.Message);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task TakeAsync_WhenTheTransactionFails_DestroysTheSessionAndThrows()
    {
        var handler = new ConsulScriptedHandler(Created, ConsulScriptedAnswer.Forbidden, Destroyed);
        var turns = CreateTurns(handler);

        await Assert.ThrowsAsync<CoordinationException>(async () =>
            await turns.TakeAsync(TurnPath, TestContext.Current.CancellationToken)
        );

        Assert.Equal(DestroyRoute, handler.Requests[^1].Target);
    }

    [Fact]
    public async Task TakeAsync_WhenTheCallerCancels_DestroysTheSessionAndThrowsCanceled()
    {
        var handler = new ConsulScriptedHandler(
            Created,
            ConsulScriptedAnswer.Unanswered,
            Destroyed
        );
        var turns = CreateTurns(handler);
        using var source = new CancellationTokenSource();

        var taking = turns.TakeAsync(TurnPath, source.Token).AsTask();
        await handler.Holding.WaitAsync(Wait, TestContext.Current.CancellationToken);
        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => taking);
        Assert.Equal(DestroyRoute, handler.Requests[^1].Target);
    }

    [Fact]
    public async Task TakeAsync_WhenTheRequestTimeoutPasses_DestroysTheSessionAndFailsAsUnavailable()
    {
        var handler = new ConsulScriptedHandler(
            Created,
            ConsulScriptedAnswer.Unanswered,
            Destroyed
        );
        var turns = CreateTurns(handler, LongTimeout);
        var taking = turns.TakeAsync(TurnPath, TestContext.Current.CancellationToken).AsTask();
        await handler.Holding.WaitAsync(Wait, TestContext.Current.CancellationToken);

        Time.Advance(LongTimeout);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            taking.WaitAsync(Wait, TestContext.Current.CancellationToken)
        );
        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(ConsulTurns.TimeoutMessage, exception.Message);
        Assert.Equal(DestroyRoute, handler.Requests[^1].Target);
    }

    #endregion

    #region GiveUpAsync Tests

    [Fact]
    public async Task GiveUpAsync_DestroysTheSession()
    {
        var handler = new ConsulScriptedHandler(Created, ConsulScriptedAnswer.Applied, Destroyed);
        var turns = CreateTurns(handler);
        var turn = await turns.TakeAsync(TurnPath, TestContext.Current.CancellationToken);

        await turn.GiveUpAsync();

        Assert.Equal(DestroyRoute, handler.Requests[^1].Target);
    }

    [Fact]
    public async Task GiveUpAsync_WhenConsulCannotDestroyTheSession_Completes()
    {
        var handler = new ConsulScriptedHandler(
            Created,
            ConsulScriptedAnswer.Applied,
            ConsulScriptedAnswer.Forbidden
        );
        var turns = CreateTurns(handler);
        var turn = await turns.TakeAsync(TurnPath, TestContext.Current.CancellationToken);

        await turn.GiveUpAsync();

        Assert.Equal(DestroyRoute, handler.Requests[^1].Target);
    }

    #endregion

    #region DestroyAsync Tests

    [Fact]
    public async Task DestroyAsync_WhenThereIsNoSession_SendsNothing()
    {
        var handler = new ConsulScriptedHandler();
        var turns = CreateTurns(handler);

        await turns.DestroyAsync(null);

        Assert.Empty(handler.Requests);
    }

    #endregion
}
