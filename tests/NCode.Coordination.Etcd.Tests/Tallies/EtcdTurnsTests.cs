// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Logging;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;
using static NCode.Coordination.Etcd.Tests.Servers.EtcdTallyAnswers;

namespace NCode.Coordination.Etcd.Tallies.Tests;

public sealed class EtcdTurnsTests : IDisposable
{
    private const string FirstToken = "AAAAAAAAAAAAAAAAAAAAAA";

    private const string SecondToken = "BBBBBBBBBBBBBBBBBBBBBB";

    private const string NoAnswer = "{}";

    private const long OwnRevision = 40;

    private const long Lease = 171;

    private const long EarlierRevision = 39;

    private const long LookedCount = 7;

    private const long LookedRevision = 41;

    private static DateTimeOffset Start { get; } = new(2026, 12, 23, 0, 0, 0, TimeSpan.Zero);

    private static TimeSpan Bound { get; } = TimeSpan.FromSeconds(30);

    private static TimeSpan LongPause { get; } = TimeSpan.FromHours(1);

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static CoordinationKey Key { get; } = Keyspace.CreateKey("a");

    private static EtcdKeys Keys { get; } = EtcdTestScope.CreateKeys();

    private MockRepository Mocks { get; } = new(MockBehavior.Strict);

    private EtcdQueuedHandler Handler { get; } = new();

    private EtcdRecordingJitter Jitter { get; } = new();

    private FakeTimeProvider Time { get; } = new(Start);

    private FakeLogger<EtcdTurns> Logger { get; } = new();

    private EtcdTestScope Scope { get; } = new();

    private EtcdTally Tally { get; } = new(Key, Keys, EtcdKeys.Counters);

    public void Dispose()
    {
        Scope.Dispose();
        Mocks.VerifyAll();
    }

    private EtcdTurns CreateTurns(params IEnumerable<string> tokens) => CreateTurns(Jitter, tokens);

    private EtcdTurns CreateTurns(IEtcdJitter jitter, params IEnumerable<string> tokens)
    {
        var server = EtcdScriptedServers.Create(Scope, Handler);
        var leases = new EtcdLeases(server, Time);
        var conflicts = new EtcdConflicts(1, Time, jitter);
        var queue = new Queue<string>(tokens);
        var source = Mocks.Create<IEtcdTokens>();
        if (queue.Count > 0)
        {
            source.Setup(x => x.NextOwnerToken()).Returns(queue.Dequeue).Verifiable();
        }

        return new EtcdTurns(server, leases, conflicts, source.Object, Time, Logger);
    }

    private void AnswerJoin(params IEnumerable<long> turns)
    {
        var granted = Granted(Lease, EtcdLeaseTerm.MinimumSeconds);
        Handler.Answer(HttpStatusCode.OK, granted);
        var waiting = Turns(turns);
        var joined = Held(OwnRevision, Done, waiting, Empty);
        Handler.Answer(HttpStatusCode.OK, joined);
    }

    private void AnswerLook(params IEnumerable<long> turns)
    {
        var waiting = Turns(turns);
        var stored = Stored(Key, LookedCount, LookedRevision);
        var looked = Held(42, waiting, stored);
        Handler.Answer(HttpStatusCode.OK, looked);
    }

    private void AssertGivesUp(string token)
    {
        var transactions = TransactionsOf(Handler);
        var last = transactions[^1];
        var operation = Assert.Single(last.Success);
        var name = Tally.TurnName(token);
        Assert.Equal(name, operation.RequestDeleteRange?.Key);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullServer_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope, Handler);
        var leases = new EtcdLeases(server, Time);
        var conflicts = EtcdTestScope.CreateConflicts();
        var tokens = new EtcdRandomTokens();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdTurns(null!, leases, conflicts, tokens, Time, Logger)
        );

        Assert.Equal("server", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullLeases_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope, Handler);
        var conflicts = EtcdTestScope.CreateConflicts();
        var tokens = new EtcdRandomTokens();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdTurns(server, null!, conflicts, tokens, Time, Logger)
        );

        Assert.Equal("leases", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullConflicts_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope, Handler);
        var leases = new EtcdLeases(server, Time);
        var tokens = new EtcdRandomTokens();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdTurns(server, leases, null!, tokens, Time, Logger)
        );

        Assert.Equal("conflicts", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullTokens_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope, Handler);
        var leases = new EtcdLeases(server, Time);
        var conflicts = EtcdTestScope.CreateConflicts();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdTurns(server, leases, conflicts, null!, Time, Logger)
        );

        Assert.Equal("tokens", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullTime_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope, Handler);
        var leases = new EtcdLeases(server, Time);
        var conflicts = EtcdTestScope.CreateConflicts();
        var tokens = new EtcdRandomTokens();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdTurns(server, leases, conflicts, tokens, null!, Logger)
        );

        Assert.Equal("time", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullLogger_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope, Handler);
        var leases = new EtcdLeases(server, Time);
        var conflicts = EtcdTestScope.CreateConflicts();
        var tokens = new EtcdRandomTokens();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdTurns(server, leases, conflicts, tokens, Time, null!)
        );

        Assert.Equal("logger", exception.ParamName);
    }

    #endregion

    #region TakeAsync Tests

    [Fact]
    public async Task TakeAsync_NoEarlierTurn_ReturnsItsTurnWithoutAPause()
    {
        var turns = CreateTurns(FirstToken);
        AnswerJoin(OwnRevision);

        var turn = await turns.TakeAsync([Tally], TestContext.Current.CancellationToken);

        var name = Assert.Single(turn.Names);
        var expected = Tally.TurnName(FirstToken);
        Assert.Equal(expected, name);
        Assert.Equal(OwnRevision, turn.Revision);
        Assert.False(turn.IsSpent);
        Assert.Empty(Jitter.Ceilings);
    }

    [Fact]
    public async Task TakeAsync_ALaterTurnWaits_DoesNotWaitForIt()
    {
        var turns = CreateTurns(FirstToken);
        AnswerJoin(OwnRevision, OwnRevision + 1);

        await turns.TakeAsync([Tally], TestContext.Current.CancellationToken);

        Assert.Empty(Jitter.Ceilings);
    }

    [Fact]
    public async Task TakeAsync_EarlierTurns_LooksUntilNoneIsLeft()
    {
        var turns = CreateTurns(FirstToken);
        AnswerJoin(38, EarlierRevision, OwnRevision);
        AnswerLook(EarlierRevision, OwnRevision);
        AnswerLook(OwnRevision);

        var turn = await turns.TakeAsync([Tally], TestContext.Current.CancellationToken);

        Assert.Equal(OwnRevision, turn.Revision);
        Assert.Equal([EtcdTurns.PausePerTurn * 2, EtcdTurns.PausePerTurn], Jitter.Ceilings);
    }

    [Fact]
    public async Task TakeAsync_ItsTurnComes_LoadsTheCountOfThatLook()
    {
        var turns = CreateTurns(FirstToken);
        AnswerJoin(EarlierRevision, OwnRevision);
        AnswerLook(OwnRevision);

        await turns.TakeAsync([Tally], TestContext.Current.CancellationToken);

        Assert.True(Tally.IsKnown);
        Assert.Equal(LookedCount, Tally.Count);
        Assert.Equal(LookedRevision, Tally.Revision);
    }

    [Fact]
    public async Task TakeAsync_ItsKeyEndsWhileItWaits_TakesALaterTurn()
    {
        var turns = CreateTurns(FirstToken, SecondToken);
        AnswerJoin(EarlierRevision, OwnRevision);
        AnswerLook(EarlierRevision);
        AnswerJoin(OwnRevision);

        var turn = await turns.TakeAsync([Tally], TestContext.Current.CancellationToken);

        var name = Assert.Single(turn.Names);
        var expected = Tally.TurnName(SecondToken);
        Assert.Equal(expected, name);
    }

    [Fact]
    public async Task TakeAsync_NoTurnWithinTheRequestTimeout_GivesUpAndThrowsUnavailable()
    {
        var jitter = new EtcdRecordingJitter { Delay = LongPause };
        var turns = CreateTurns(jitter, FirstToken);
        AnswerJoin(EarlierRevision, OwnRevision);
        Handler.Answer(HttpStatusCode.OK, NoAnswer);
        var taking = turns.TakeAsync([Tally], TestContext.Current.CancellationToken).AsTask();
        Assert.False(taking.IsCompleted);

        Time.Advance(EtcdSettings.DefaultRequestTimeout);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            taking.WaitAsync(Bound, TestContext.Current.CancellationToken)
        );
        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdTurns.TimeoutMessage, exception.Message);
        AssertGivesUp(FirstToken);
    }

    [Fact]
    public async Task TakeAsync_CanceledWhileItWaits_GivesUpAndThrowsOperationCanceled()
    {
        using var source = new CancellationTokenSource();
        var jitter = new EtcdRecordingJitter { Delay = LongPause };
        var turns = CreateTurns(jitter, FirstToken);
        AnswerJoin(EarlierRevision, OwnRevision);
        Handler.Answer(HttpStatusCode.OK, NoAnswer);
        var taking = turns.TakeAsync([Tally], source.Token).AsTask();

        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            taking.WaitAsync(Bound, TestContext.Current.CancellationToken)
        );
        AssertGivesUp(FirstToken);
    }

    [Fact]
    public async Task TakeAsync_TheKeysAreAnsweredWithoutARevision_GivesUpAndThrowsUnavailable()
    {
        var turns = CreateTurns(FirstToken);
        var granted = Granted(Lease, EtcdLeaseTerm.MinimumSeconds);
        Handler.Answer(HttpStatusCode.OK, granted);
        Handler.Answer(HttpStatusCode.OK, HeldWithoutRevision);
        Handler.Answer(HttpStatusCode.OK, NoAnswer);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            turns.TakeAsync([Tally], TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        AssertGivesUp(FirstToken);
    }

    [Fact]
    public async Task TakeAsync_CanceledBeforeItStarts_GivesUpAndThrowsOperationCanceled()
    {
        using var source = new CancellationTokenSource();
        await source.CancelAsync();
        var turns = CreateTurns(FirstToken);
        var granted = Granted(Lease, EtcdLeaseTerm.MinimumSeconds);
        Handler.Answer(HttpStatusCode.OK, granted);
        Handler.Answer(HttpStatusCode.OK, NoAnswer);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            turns.TakeAsync([Tally], source.Token).AsTask()
        );

        AssertGivesUp(FirstToken);
    }

    [Fact]
    public async Task TakeAsync_ALookFails_GivesUpAndThrowsTheFailure()
    {
        var turns = CreateTurns(FirstToken);
        AnswerJoin(EarlierRevision, OwnRevision);
        Handler.Answer(HttpStatusCode.BadRequest, NoAnswer);
        Handler.Answer(HttpStatusCode.OK, NoAnswer);

        await Assert.ThrowsAsync<CoordinationException>(() =>
            turns.TakeAsync([Tally], TestContext.Current.CancellationToken).AsTask()
        );

        AssertGivesUp(FirstToken);
    }

    #endregion

    #region GiveUpAsync Tests

    [Fact]
    public async Task GiveUpAsync_TheDeleteFails_LogsAWarningAndReturns()
    {
        var turns = CreateTurns();
        var name = Tally.TurnName(FirstToken);
        Handler.Answer(HttpStatusCode.BadRequest, NoAnswer);

        await turns.GiveUpAsync([name], TestContext.Current.CancellationToken);

        var records = Logger.Collector.GetSnapshot();
        var record = Assert.Single(records);
        Assert.Equal(EventIds.TurnReleaseFailed, record.Id.Id);
        Assert.Equal(LogLevel.Warning, record.Level);
        Assert.IsType<CoordinationException>(record.Exception);
    }

    [Fact]
    public async Task GiveUpAsync_TheDeleteSucceeds_LogsNothing()
    {
        var turns = CreateTurns();
        var name = Tally.TurnName(FirstToken);
        Handler.Answer(HttpStatusCode.OK, NoAnswer);

        await turns.GiveUpAsync([name], TestContext.Current.CancellationToken);

        Assert.Equal(0, Logger.Collector.Count);
    }

    #endregion
}
