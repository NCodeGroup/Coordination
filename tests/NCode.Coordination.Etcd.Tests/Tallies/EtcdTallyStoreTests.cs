// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;
using static NCode.Coordination.Etcd.Tests.Servers.EtcdTallyAnswers;

namespace NCode.Coordination.Etcd.Tallies.Tests;

public sealed class EtcdTallyStoreTests : IDisposable
{
    private const long Lease = 171;

    private const long TurnRevision = 40;

    private const long StoredCount = 5;

    private const long ReadRevision = 3;

    private const long WrittenRevision = 4;

    private const long LaterRevision = 41;

    private const long LeaseSeconds = 60;

    private const long LeftRevision = 42;

    private const long TurnCount = 8;

    private const long ChangedRevision = 6;

    private const long WrittenCount = StoredCount + 1;

    private const long TurnReadRevision = 9;

    private const long CountAfterTurn = TurnCount + 1;

    private const long ChangedCount = 8;

    private const long RewrittenRevision = 7;

    private const long CountAfterChange = ChangedCount + 1;

    private static DateTimeOffset Start { get; } = new(2026, 12, 23, 0, 0, 0, TimeSpan.Zero);

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static CoordinationKey Key { get; } = Keyspace.CreateKey("a");

    private static TimeSpan Minute { get; } = TimeSpan.FromMinutes(1);

    private static TimeToLive TimeToLive { get; } = new(Minute);

    private static EtcdKeys Keys { get; } = EtcdTestScope.CreateKeys();

    private EtcdQueuedHandler Handler { get; } = new();

    private EtcdRecordingJitter Jitter { get; } = new();

    private FakeTimeProvider Time { get; } = new(Start);

    private EtcdTestScope Scope { get; } = new();

    private EtcdTally Tally { get; } = new(Key, Keys, EtcdKeys.Counters);

    public void Dispose() => Scope.Dispose();

    private EtcdTallyStore CreateStore(int maxAttempts)
    {
        var server = EtcdScriptedServers.Create(Scope, Handler);
        var leases = new EtcdLeases(server, Time);
        var conflicts = new EtcdConflicts(maxAttempts, Time, Jitter);
        var turns = CreateTurns(server, leases, conflicts);

        return new EtcdTallyStore(server, leases, conflicts, turns);
    }

    private EtcdTurns CreateTurns(EtcdServer server, EtcdLeases leases, EtcdConflicts conflicts)
    {
        var tokens = new EtcdRandomTokens();

        return new EtcdTurns(
            server,
            leases,
            conflicts,
            tokens,
            Time,
            NullLogger<EtcdTurns>.Instance
        );
    }

    private EtcdTallyGroup CreateGroup()
    {
        var step = new EtcdTallyStep(Key, 1, long.MaxValue, TimeToLive);
        var call = new EtcdTallyCall([step], CancellationToken.None);
        call.Tallies.Add(Tally);
        call.StepTallies.Add(Tally);
        var group = new EtcdTallyGroup();
        group.Add(call);

        return group;
    }

    private void Answer(string body) => Handler.Answer(HttpStatusCode.OK, body);

    /// <summary>
    /// Answers the read of a counter that holds 5, then refuses each attempt that takes no turn.
    /// </summary>
    private void AnswerLostAttempts()
    {
        var stored = Stored(Key, StoredCount, ReadRevision);
        var read = Held(ReadRevision, stored);
        Answer(read);
        for (var attempt = 0; attempt < EtcdTallyStore.AttemptsBeforeTurn; attempt++)
        {
            var refused = Refused(ReadRevision, stored);
            Answer(refused);
        }
    }

    /// <summary>
    /// Answers the lease and the keys of a turn that comes at once.
    /// </summary>
    /// <param name="count">The count that the counter holds.</param>
    private void AnswerTurn(long count)
    {
        var granted = Granted(Lease, EtcdLeaseTerm.MinimumSeconds);
        Answer(granted);
        var waiting = Turns(TurnRevision);
        var stored = Stored(Key, count, TurnReadRevision);
        var joined = Held(TurnRevision, Done, waiting, stored);
        Answer(joined);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullServer_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope, Handler);
        var leases = new EtcdLeases(server, Time);
        var conflicts = EtcdTestScope.CreateConflicts();
        var turns = CreateTurns(server, leases, conflicts);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdTallyStore(null!, leases, conflicts, turns)
        );

        Assert.Equal("server", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullLeases_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope, Handler);
        var leases = new EtcdLeases(server, Time);
        var conflicts = EtcdTestScope.CreateConflicts();
        var turns = CreateTurns(server, leases, conflicts);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdTallyStore(server, null!, conflicts, turns)
        );

        Assert.Equal("leases", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullConflicts_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope, Handler);
        var leases = new EtcdLeases(server, Time);
        var conflicts = EtcdTestScope.CreateConflicts();
        var turns = CreateTurns(server, leases, conflicts);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdTallyStore(server, leases, null!, turns)
        );

        Assert.Equal("conflicts", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullTurns_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope, Handler);
        var leases = new EtcdLeases(server, Time);
        var conflicts = EtcdTestScope.CreateConflicts();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdTallyStore(server, leases, conflicts, null!)
        );

        Assert.Equal("turns", exception.ParamName);
    }

    #endregion

    #region ApplyAsync Tests

    [Fact]
    public async Task ApplyAsync_UnknownCount_ReadsItThenWritesTheSum()
    {
        var store = CreateStore(1);
        var group = CreateGroup();
        var stored = Stored(Key, StoredCount, ReadRevision);
        var read = Held(ReadRevision, stored);
        var written = Held(WrittenRevision, Done);
        Answer(read);
        Answer(written);

        var plan = await store.ApplyAsync(group, TestContext.Current.CancellationToken);

        Assert.Equal([WrittenCount], plan.Results[0]?.Counts);
        var transactions = TransactionsOf(Handler);
        Assert.Equal(2, transactions.Count);
        var counts = CountsWritten(transactions[1]);
        Assert.Equal([WrittenCount], counts);
        Assert.Equal(WrittenCount, Tally.Count);
        Assert.Equal(WrittenRevision, Tally.Revision);
    }

    [Fact]
    public async Task ApplyAsync_TheWriteIsAnsweredWithoutARevision_LeavesTheCountUnknown()
    {
        var store = CreateStore(1);
        var group = CreateGroup();
        Tally.Store(StoredCount, ReadRevision);
        Answer(HeldWithoutRevision);

        await store.ApplyAsync(group, TestContext.Current.CancellationToken);

        Assert.False(Tally.IsKnown);
    }

    [Fact]
    public async Task ApplyAsync_KnownCount_WritesWithoutARead()
    {
        var store = CreateStore(1);
        var group = CreateGroup();
        Tally.Store(StoredCount, ReadRevision);
        var written = Held(WrittenRevision, Done);
        Answer(written);

        var plan = await store.ApplyAsync(group, TestContext.Current.CancellationToken);

        Assert.Equal([WrittenCount], plan.Results[0]?.Counts);
        var transactions = TransactionsOf(Handler);
        var request = Assert.Single(transactions);
        Assert.Equal(ReadRevision, request.Compare[0].ModRevision);
    }

    [Fact]
    public async Task ApplyAsync_AbsentCounter_AttachesItToALeaseOfItsTimeToLive()
    {
        var store = CreateStore(1);
        var group = CreateGroup();
        var read = Held(ReadRevision, Empty);
        var granted = Granted(Lease, LeaseSeconds);
        var written = Held(WrittenRevision, Done);
        Answer(read);
        Answer(granted);
        Answer(written);

        await store.ApplyAsync(group, TestContext.Current.CancellationToken);

        var transactions = TransactionsOf(Handler);
        Assert.Equal(Lease, transactions[1].Success[0].RequestPut?.Lease);
    }

    [Fact]
    public async Task ApplyAsync_AnotherWriterChangedTheCounter_WritesTheSumOfTheCountItReadAgain()
    {
        var store = CreateStore(2);
        var group = CreateGroup();
        Tally.Store(StoredCount, ReadRevision);
        var stored = Stored(Key, ChangedCount, ChangedRevision);
        var refused = Refused(ChangedRevision, stored);
        var written = Held(RewrittenRevision, Done);
        Answer(refused);
        Answer(written);

        var plan = await store.ApplyAsync(group, TestContext.Current.CancellationToken);

        Assert.Equal([CountAfterChange], plan.Results[0]?.Counts);
        var transactions = TransactionsOf(Handler);
        Assert.Equal(2, transactions.Count);
        Assert.Equal(ChangedRevision, transactions[1].Compare[0].ModRevision);
    }

    [Fact]
    public async Task ApplyAsync_KnownCountThatWouldOverflow_ReadsAgainBeforeItDecides()
    {
        var store = CreateStore(1);
        var group = CreateGroup();
        Tally.Store(long.MaxValue, ReadRevision);
        var granted = Granted(Lease, LeaseSeconds);
        var read = Held(5, Empty);
        var written = Held(6, Done);
        Answer(read);
        Answer(granted);
        Answer(written);

        var plan = await store.ApplyAsync(group, TestContext.Current.CancellationToken);

        Assert.Equal([1L], plan.Results[0]?.Counts);
    }

    [Fact]
    public async Task ApplyAsync_EveryAttemptMeetsAChange_ThrowsUnavailableWithNothingWritten()
    {
        var store = CreateStore(EtcdTallyStore.AttemptsBeforeTurn);
        var group = CreateGroup();
        AnswerLostAttempts();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            store.ApplyAsync(group, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdConflicts.ExhaustedMessage, exception.Message);
    }

    [Fact]
    public async Task ApplyAsync_LostAttempts_TakesATurnThatItsWriteSpends()
    {
        var store = CreateStore(EtcdTallyStore.AttemptsBeforeTurn + 1);
        var group = CreateGroup();
        AnswerLostAttempts();
        AnswerTurn(TurnCount);
        var written = Held(LaterRevision, Done, Done);
        Answer(written);

        var plan = await store.ApplyAsync(group, TestContext.Current.CancellationToken);

        Assert.Equal([CountAfterTurn], plan.Results[0]?.Counts);
        var transactions = TransactionsOf(Handler);
        var write = transactions[^1];
        Assert.Equal(TurnRevision, write.Compare[1].CreateRevision);
        Assert.Equal(write.Compare[1].Key, write.Success[1].RequestDeleteRange?.Key);
    }

    [Fact]
    public async Task ApplyAsync_TheWriteOfATurnIsRefused_GivesTheTurnUp()
    {
        var store = CreateStore(EtcdTallyStore.AttemptsBeforeTurn + 1);
        var group = CreateGroup();
        AnswerLostAttempts();
        AnswerTurn(TurnCount);
        var stored = Stored(Key, CountAfterTurn, LaterRevision);
        var refused = Refused(LaterRevision, stored);
        var left = Held(LeftRevision, Done);
        Answer(refused);
        Answer(left);

        await Assert.ThrowsAsync<CoordinationException>(() =>
            store.ApplyAsync(group, TestContext.Current.CancellationToken).AsTask()
        );

        var transactions = TransactionsOf(Handler);
        var operation = Assert.Single(transactions[^1].Success);
        Assert.Equal(transactions[^2].Compare[1].Key, operation.RequestDeleteRange?.Key);
    }

    [Fact]
    public async Task ApplyAsync_NothingToWriteInATurn_GivesTheTurnUp()
    {
        var store = CreateStore(EtcdTallyStore.AttemptsBeforeTurn + 1);
        var group = CreateGroup();
        AnswerLostAttempts();
        AnswerTurn(long.MaxValue);
        var stored = Stored(Key, long.MaxValue, TurnReadRevision);
        var read = Held(LaterRevision, stored);
        var left = Held(LeftRevision, Done);
        Answer(read);
        Answer(left);

        var plan = await store.ApplyAsync(group, TestContext.Current.CancellationToken);

        Assert.Null(plan.Results[0]);
        var transactions = TransactionsOf(Handler);
        var operation = Assert.Single(transactions[^1].Success);
        Assert.NotNull(operation.RequestDeleteRange);
    }

    #endregion
}
