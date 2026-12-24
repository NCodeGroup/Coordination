// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.IO.Pipelines;
using System.Net;
using System.Text;
using NCode.Coordination.Etcd.Counters;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Values;
using NCode.Coordination.Etcd.Wire;
using static NCode.Coordination.Etcd.Tests.Servers.EtcdTallyAnswers;

namespace NCode.Coordination.Etcd.Tallies.Tests;

public sealed class EtcdTalliesTests(EtcdServers servers) : IDisposable
{
    private const int MaxConflictAttempts = EtcdSettings.DefaultMaxConflictAttempts;

    private const long ReadCount = 5;

    private const long ReadRevision = 3;

    private const long FirstWriteRevision = 4;

    private const long SecondWriteRevision = 5;

    private const long CountAfterOneStep = ReadCount + 1;

    private const long CountAfterTwoSteps = ReadCount + 2;

    private const long CountAfterThreeSteps = ReadCount + 3;

    private const string RunningCaller = "running";

    private const string WaitingCaller = "waiting";

    private static TimeSpan Bound { get; } = TimeSpan.FromSeconds(30);

    private static TimeSpan Minute { get; } = TimeSpan.FromMinutes(1);

    private static TimeToLive TimeToLive { get; } = new(Minute);

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static CoordinationKey First { get; } = Keyspace.CreateKey("a");

    private static CoordinationKey Second { get; } = Keyspace.CreateKey("b");

    private static CoordinationKey Third { get; } = Keyspace.CreateKey("c");

    private static EtcdTallyStep[] ToFirst { get; } = Steps(First);

    private static EtcdTallyStep[] ToSecond { get; } = Steps(Second);

    private static EtcdTallyStep[] ToFirstAndSecond { get; } = Steps(First, Second);

    private static EtcdTallyStep[] ToFirstAndThird { get; } = Steps(First, Third);

    private static EtcdTallyStep[] Steps(params IEnumerable<CoordinationKey> keys) =>
        keys.Select(key => new EtcdTallyStep(key, 1, long.MaxValue, TimeToLive)).ToArray();

    private static EtcdConflicts CreateConflicts()
    {
        var jitter = new EtcdRandomJitter();

        return new EtcdConflicts(MaxConflictAttempts, TimeProvider.System, jitter);
    }

    private static async ValueTask<CounterBatchResult> SettleAsync(
        Task<CounterBatchResult> call,
        CancellationToken cancellationToken
    ) => await call.WaitAsync(Bound, cancellationToken);

    private static async ValueTask EndAsync(
        PipeWriter writer,
        string body,
        CancellationToken cancellationToken
    )
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        await writer.WriteAsync(bytes, cancellationToken);
        await writer.CompleteAsync();
    }

    private static async ValueTask<List<long>> AddRepeatedlyAsync(
        EtcdTallies tallies,
        CoordinationKey key,
        int calls,
        CancellationToken cancellationToken
    )
    {
        var steps = Steps(key);
        List<long> counts = [];
        for (var call = 0; call < calls; call++)
        {
            var result = await tallies.AddAsync(steps, cancellationToken);
            counts.Add(result.Counts[0]);
        }

        return counts;
    }

    private EtcdQueuedHandler Handler { get; } = new();

    private EtcdTestScope Scope { get; } = new();

    private EtcdServiceSetup<EtcdTallies> Setup { get; } = new(servers, (server, leases, _) =>
        {
            var conflicts = CreateConflicts();
            return EtcdTestScope.CreateTallies(server, leases, conflicts, EtcdCounterService.Kind);
        });

    public void Dispose()
    {
        Scope.Dispose();
        Setup.Dispose();
    }

    private EtcdTallies CreateTallies(
        HttpMessageHandler handler,
        long maxRequestBytes = EtcdSettings.DefaultMaxRequestBytes
    )
    {
        var server = EtcdScriptedServers.Create(Scope, handler);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var conflicts = EtcdTestScope.CreateConflicts();

        return EtcdTestScope.CreateTallies(
            server,
            leases,
            conflicts,
            EtcdCounterService.Kind,
            maxRequestBytes
        );
    }

    private void Answer(string body) => Handler.Answer(HttpStatusCode.OK, body);

    private void AnswerRead(params IEnumerable<CoordinationKey> keys)
    {
        var stored = keys.Select(key => Stored(key, ReadCount, ReadRevision));
        var read = Held(ReadRevision, stored);
        Answer(read);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullStore_Throws()
    {
        var keys = EtcdTestScope.CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdTallies(null!, keys, EtcdCounterService.Kind, 1)
        );

        Assert.Equal("store", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullKeys_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope, Handler);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var conflicts = EtcdTestScope.CreateConflicts();
        var store = EtcdTestScope.CreateTallyStore(server, leases, conflicts);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdTallies(store, null!, EtcdCounterService.Kind, 1)
        );

        Assert.Equal("keys", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullKind_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope, Handler);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var conflicts = EtcdTestScope.CreateConflicts();
        var store = EtcdTestScope.CreateTallyStore(server, leases, conflicts);
        var keys = EtcdTestScope.CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdTallies(store, keys, null!, 1)
        );

        Assert.Equal("kind", exception.ParamName);
    }

    #endregion

    #region AddAsync Tests

    [Fact]
    public async Task AddAsync_CallsThatWaitForAWrite_GoTogetherInTheNextOne()
    {
        var token = TestContext.Current.CancellationToken;
        var tallies = CreateTallies(Handler);
        AnswerRead(First);
        var write = Handler.AnswerWritable();
        var written = Held(SecondWriteRevision, Done);
        Answer(written);
        var running = tallies.AddAsync(ToFirst, token).AsTask();
        var second = tallies.AddAsync(ToFirst, token).AsTask();
        var third = tallies.AddAsync(ToFirst, token).AsTask();

        var held = Held(FirstWriteRevision, Done);
        await EndAsync(write, held, token);

        var results = await Task.WhenAll(running, second, third).WaitAsync(Bound, token);
        var counts = results.Select(result => result.Counts[0]);
        Assert.Equal([CountAfterOneStep, CountAfterTwoSteps, CountAfterThreeSteps], counts);
        var transactions = TransactionsOf(Handler);
        Assert.Equal(3, transactions.Count);
        var last = CountsWritten(transactions[2]);
        Assert.Equal([CountAfterThreeSteps], last);
        Assert.Equal(FirstWriteRevision, transactions[2].Compare[0].ModRevision);
    }

    [Fact]
    public async Task AddAsync_NoOtherCall_ReadsTheCountAgain()
    {
        var token = TestContext.Current.CancellationToken;
        var tallies = CreateTallies(Handler);
        var written = Held(FirstWriteRevision, Done);
        AnswerRead(First);
        Answer(written);
        AnswerRead(First);
        Answer(written);

        await tallies.AddAsync(ToFirst, token);
        await tallies.AddAsync(ToFirst, token);

        var transactions = TransactionsOf(Handler);
        Assert.Equal(4, transactions.Count);
    }

    [Fact]
    public async Task AddAsync_AnotherKey_DoesNotWaitForTheRunningWrite()
    {
        var token = TestContext.Current.CancellationToken;
        var tallies = CreateTallies(Handler);
        AnswerRead(First);
        var write = Handler.AnswerWritable();
        var running = tallies.AddAsync(ToFirst, token).AsTask();
        AnswerRead(Second);
        var written = Held(SecondWriteRevision, Done);
        Answer(written);

        var second = tallies.AddAsync(ToSecond, token).AsTask();
        var result = await SettleAsync(second, token);

        Assert.Equal([CountAfterOneStep], result.Counts);
        Assert.False(running.IsCompleted);
        var held = Held(FirstWriteRevision, Done);
        await EndAsync(write, held, token);
        await SettleAsync(running, token);
    }

    [Fact]
    public async Task AddAsync_EarlierCallWaitsForTwoKeys_KeepsALaterCallOnOneOfThemBehindIt()
    {
        var token = TestContext.Current.CancellationToken;
        var tallies = CreateTallies(Handler);
        AnswerRead(First);
        var write = Handler.AnswerWritable();
        var running = tallies.AddAsync(ToFirst, token).AsTask();
        var batch = tallies.AddAsync(ToFirstAndSecond, token).AsTask();
        var later = tallies.AddAsync(ToSecond, token).AsTask();
        AnswerRead(First, Second);
        var written = Held(SecondWriteRevision, Done, Done);
        Answer(written);

        var held = Held(FirstWriteRevision, Done);
        await EndAsync(write, held, token);

        var results = await Task.WhenAll(running, batch, later).WaitAsync(Bound, token);
        Assert.Equal([CountAfterOneStep, CountAfterOneStep], results[1].Counts);
        Assert.Equal([CountAfterTwoSteps], results[2].Counts);
        var transactions = TransactionsOf(Handler);
        var last = CountsWritten(transactions[^1]);
        Assert.Equal([CountAfterOneStep, CountAfterTwoSteps], last);
    }

    [Fact]
    public async Task AddAsync_KeysOfTwoFormingGroups_WaitsForBoth()
    {
        var token = TestContext.Current.CancellationToken;
        var tallies = CreateTallies(Handler);
        AnswerRead(First, Second);
        var write = Handler.AnswerWritable();
        var running = tallies.AddAsync(ToFirstAndSecond, token).AsTask();
        var first = tallies.AddAsync(ToFirst, token).AsTask();
        var second = tallies.AddAsync(ToSecond, token).AsTask();
        var both = tallies.AddAsync(ToFirstAndSecond, token).AsTask();
        var single = Held(SecondWriteRevision, Done);
        Answer(single);
        Answer(single);
        var pair = Held(6, Done, Done);
        Answer(pair);

        var held = Held(FirstWriteRevision, Done, Done);
        await EndAsync(write, held, token);

        var results = await Task.WhenAll(running, first, second, both).WaitAsync(Bound, token);
        Assert.Equal([CountAfterTwoSteps], results[1].Counts);
        Assert.Equal([CountAfterTwoSteps], results[2].Counts);
        Assert.Equal([CountAfterThreeSteps, CountAfterThreeSteps], results[3].Counts);
        var transactions = TransactionsOf(Handler);
        Assert.Equal(5, transactions.Count);
    }

    [Fact]
    public async Task AddAsync_WaitingCallsPastTheRequestLimit_GoInGroupsOfTheirOwn()
    {
        var token = TestContext.Current.CancellationToken;
        var tallies = CreateTallies(Handler, 1);
        AnswerRead(First);
        var write = Handler.AnswerWritable();
        var running = tallies.AddAsync(ToFirst, token).AsTask();
        var withSecond = tallies.AddAsync(ToFirstAndSecond, token).AsTask();
        var withThird = tallies.AddAsync(ToFirstAndThird, token).AsTask();
        var written = Held(SecondWriteRevision, Done, Done);
        AnswerRead(First, Second);
        Answer(written);
        AnswerRead(First, Third);
        Answer(written);

        var held = Held(FirstWriteRevision, Done);
        await EndAsync(write, held, token);

        await Task.WhenAll(running, withSecond, withThird).WaitAsync(Bound, token);
        var transactions = TransactionsOf(Handler);
        Assert.Equal(6, transactions.Count);
        Assert.Equal(2, transactions[3].Success.Length);
        Assert.Equal(2, transactions[5].Success.Length);
    }

    [Fact]
    public async Task AddAsync_CanceledWhileItWaits_AddsNothing()
    {
        var token = TestContext.Current.CancellationToken;
        using var source = new CancellationTokenSource();
        var tallies = CreateTallies(Handler);
        AnswerRead(First);
        var write = Handler.AnswerWritable();
        var written = Held(SecondWriteRevision, Done);
        Answer(written);
        var running = tallies.AddAsync(ToFirst, token).AsTask();
        var canceled = tallies.AddAsync(ToFirst, source.Token).AsTask();
        var last = tallies.AddAsync(ToFirst, token).AsTask();

        await source.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled);
        var held = Held(FirstWriteRevision, Done);
        await EndAsync(write, held, token);

        await SettleAsync(running, token);
        var result = await SettleAsync(last, token);
        Assert.Equal([CountAfterTwoSteps], result.Counts);
    }

    [Fact]
    public async Task AddAsync_CanceledWhileItsWriteRuns_LetsTheWriteFinish()
    {
        var token = TestContext.Current.CancellationToken;
        using var source = new CancellationTokenSource();
        var tallies = CreateTallies(Handler);
        AnswerRead(First);
        var write = Handler.AnswerWritable();
        var written = Held(SecondWriteRevision, Done);
        Answer(written);
        var canceled = tallies.AddAsync(ToFirst, source.Token).AsTask();
        var next = tallies.AddAsync(ToFirst, token).AsTask();

        await source.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled);
        var held = Held(FirstWriteRevision, Done);
        await EndAsync(write, held, token);

        var result = await SettleAsync(next, token);
        Assert.Equal([CountAfterTwoSteps], result.Counts);
    }

    [Fact]
    public async Task AddAsync_TheWriteFails_FailsEachCallOfItsGroup()
    {
        var token = TestContext.Current.CancellationToken;
        var tallies = CreateTallies(Handler);
        AnswerRead(First);
        var write = Handler.AnswerWritable();
        Handler.Answer(HttpStatusCode.InternalServerError, Done);
        var running = tallies.AddAsync(ToFirst, token).AsTask();
        var second = tallies.AddAsync(ToFirst, token).AsTask();
        var third = tallies.AddAsync(ToFirst, token).AsTask();

        var held = Held(FirstWriteRevision, Done);
        await EndAsync(write, held, token);

        await SettleAsync(running, token);
        var secondFailure = await Assert.ThrowsAsync<CoordinationException>(() => second);
        var thirdFailure = await Assert.ThrowsAsync<CoordinationException>(() => third);
        Assert.Equal(CoordinationErrorCodes.Unavailable, secondFailure.Code);
        Assert.True(secondFailure.OutcomeUnknown);
        Assert.Same(secondFailure, thirdFailure);
    }

    [Fact]
    public async Task AddAsync_TheWriteBeforeFailed_ReadsTheCountAgain()
    {
        var token = TestContext.Current.CancellationToken;
        var tallies = CreateTallies(Handler);
        AnswerRead(First);
        var write = Handler.AnswerWritable();
        var running = tallies.AddAsync(ToFirst, token).AsTask();
        var next = tallies.AddAsync(ToFirst, token).AsTask();
        AnswerRead(First);
        var written = Held(SecondWriteRevision, Done);
        Answer(written);

        await EndAsync(write, "not JSON", token);

        await Assert.ThrowsAsync<CoordinationException>(() => running);
        var result = await SettleAsync(next, token);
        Assert.Equal([CountAfterOneStep], result.Counts);
        var transactions = TransactionsOf(Handler);
        Assert.Equal(4, transactions.Count);
    }

    [Fact]
    public async Task AddAsync_OneCallOfAGroupWouldOverflow_FailsOnlyThatCall()
    {
        var token = TestContext.Current.CancellationToken;
        var tallies = CreateTallies(Handler);
        AnswerRead(First);
        var write = Handler.AnswerWritable();
        var written = Held(SecondWriteRevision, Done);
        Answer(written);
        var tooMuch = new EtcdTallyStep(First, long.MaxValue, long.MaxValue, TimeToLive);
        var running = tallies.AddAsync(ToFirst, token).AsTask();
        var overflowing = tallies.AddAsync([tooMuch], token).AsTask();
        var last = tallies.AddAsync(ToFirst, token).AsTask();

        var held = Held(FirstWriteRevision, Done);
        await EndAsync(write, held, token);

        await SettleAsync(running, token);
        var exception = await Assert.ThrowsAsync<CoordinationException>(() => overflowing);
        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdCounterService.OverflowMessage, exception.Message);
        var result = await SettleAsync(last, token);
        Assert.Equal([CountAfterTwoSteps], result.Counts);
    }

    [Fact]
    public async Task AddAsync_WaitingCall_SendsItsRequestInItsOwnExecutionContext()
    {
        var token = TestContext.Current.CancellationToken;
        var recorder = new FlowRecorder(Handler);
        var tallies = CreateTallies(recorder);
        AnswerRead(First);
        var write = Handler.AnswerWritable();
        var written = Held(SecondWriteRevision, Done);
        Answer(written);
        FlowRecorder.Caller.Value = RunningCaller;
        var running = tallies.AddAsync(ToFirst, token).AsTask();
        FlowRecorder.Caller.Value = WaitingCaller;
        var waiting = tallies.AddAsync(ToFirst, token).AsTask();
        FlowRecorder.Caller.Value = null;

        var held = Held(FirstWriteRevision, Done);
        await EndAsync(write, held, token);

        await Task.WhenAll(running, waiting).WaitAsync(Bound, token);
        Assert.Equal([RunningCaller, RunningCaller, WaitingCaller], recorder.Callers);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task AddAsync_ProvidersContendForOneCounter_GivesEachCallACountOfItsOwn(
        string release
    )
    {
        const int providers = 4;
        const int callers = 8;
        const int calls = 10;
        var token = TestContext.Current.CancellationToken;
        var key = Setup.Keyspace.CreateKey("hot");
        List<Task<List<long>>> running = [];
        for (var provider = 0; provider < providers; provider++)
        {
            var (_, tallies) = Setup.Create(release);
            for (var caller = 0; caller < callers; caller++)
            {
                var adding = AddRepeatedlyAsync(tallies, key, calls, token).AsTask();
                running.Add(adding);
            }
        }

        var counts = await Task.WhenAll(running);

        var sorted = counts.SelectMany(count => count).Order();
        var expected = Enumerable
            .Range(1, providers * callers * calls)
            .Select(count => (long)count);
        Assert.Equal(expected, sorted);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task AddAsync_ATurnWhoseHolderDied_AppliesOnceTheLeaseOfTheTurnEnds(string release)
    {
        var token = TestContext.Current.CancellationToken;
        var (server, tallies) = Setup.Create(release);
        var key = Setup.Keyspace.CreateKey("held");
        var leases = new EtcdLeases(server, TimeProvider.System);
        var tally = new EtcdTally(key, Setup.Keys, EtcdKeys.Counters);
        var tokens = new EtcdRandomTokens();
        var owner = tokens.NextOwnerToken();
        var name = tally.TurnName(owner);
        var marker = EtcdStates.WriteMarker();
        await leases.AttachAsync(
            EtcdTurns.Lifetime,
            (lease, cancellationToken) =>
            {
                var put = new EtcdPutRequest
                {
                    Key = name,
                    Value = marker,
                    Lease = lease,
                };
                return server.PutAsync(put, cancellationToken);
            },
            token
        );

        var steps = Steps(key);

        var result = await tallies.AddAsync(steps, token);

        Assert.Equal([1L], result.Counts);
        var range = new EtcdRangeRequest { Key = name };
        var left = await server.RangeAsync(range, token);
        Assert.Empty(left.Kvs);
    }

    #endregion

    /// <summary>
    /// Records the caller whose execution context each request runs in.
    /// </summary>
    private sealed class FlowRecorder(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        /// <summary>
        /// Gets the name of the caller, which flows with the execution context.
        /// </summary>
        public static AsyncLocal<string?> Caller { get; } = new();

        /// <summary>
        /// Gets the caller of each request, in the order of the requests.
        /// </summary>
        public List<string?> Callers { get; } = [];

        /// <inheritdoc />
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            Callers.Add(Caller.Value);
            return base.SendAsync(request, cancellationToken);
        }
    }
}
