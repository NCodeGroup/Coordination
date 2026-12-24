// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Tallies.Tests;

public sealed class ConsulTallyRunnerTests : IDisposable
{
    private const string Id = "0ddbea7d-4e4a-8513-5874-b4f82890d678";

    private const string Path = "ncode-coordination/prod/ttcell/_c/ta/";

    private const int TakingTurns = 8;

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static ConsulScriptedAnswer Created { get; } =
        ConsulScriptedAnswer.Ok($$"""{"ID":"{{Id}}"}""");

    private static ConsulScriptedAnswer Destroyed { get; } = ConsulScriptedAnswer.Ok("true");

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private static ConsulTallyCall<int, int> CallOf(params ConsulTallyTarget[] targets) =>
        new(1, targets, CancellationToken.None);

    private static ConsulTallyTarget TargetOf()
    {
        var key = Keyspace.CreateKey("a");

        return new ConsulTallyTarget(key, Path);
    }

    private static ConsulTallyCall<int, int> OneCall()
    {
        var target = TargetOf();

        return CallOf(target);
    }

    private StoppingRunner CreateRunner(ConsulScriptedHandler handler, int maxAttempts)
    {
        var time = new FakeTimeProvider(Start);
        var store = ConsulScriptedServers.CreateStore(Scope, handler, time, maxAttempts);
        var turns = ConsulScriptedServers.CreateTurns(store);

        return new StoppingRunner(store, turns);
    }

    #region RunAsync Tests

    [Fact]
    public async Task RunAsync_WhenTheFirstTriesAreStopped_GuardsThemWithTheTurnKeyNotExisting()
    {
        var handler = new ConsulScriptedHandler(Created, ConsulScriptedAnswer.Applied, Destroyed);
        var runner = CreateRunner(handler, TakingTurns);
        runner.StopTries = ConsulTallyRunner<int, int>.AttemptsBeforeTurn;

        var call = OneCall();
        await runner.RunAsync([call], TestContext.Current.CancellationToken);

        var stopped = runner.Guards.Take(ConsulTallyRunner<int, int>.AttemptsBeforeTurn);

        Assert.All(stopped, guard => Assert.Equal(ConsulTxnKv.Verbs.CheckNotExists, guard?.Verb));
    }

    [Fact]
    public async Task RunAsync_WhenTheTriesAfterTheFirstThreeAreStopped_TakesTheTurnAndGuardsWithItsSession()
    {
        var handler = new ConsulScriptedHandler(Created, ConsulScriptedAnswer.Applied, Destroyed);
        var runner = CreateRunner(handler, TakingTurns);
        runner.StopTries = ConsulTallyRunner<int, int>.AttemptsBeforeTurn;

        var call = OneCall();
        await runner.RunAsync([call], TestContext.Current.CancellationToken);

        var guard = runner.Guards[^1];
        Assert.Equal(ConsulTxnKv.Verbs.CheckSession, guard?.Verb);
        Assert.Equal(Id, guard?.Session);
    }

    [Fact]
    public async Task RunAsync_WhenItHoldsTheTurn_DestroysTheTurnsSessionLast()
    {
        var handler = new ConsulScriptedHandler(Created, ConsulScriptedAnswer.Applied, Destroyed);
        var runner = CreateRunner(handler, TakingTurns);
        runner.StopTries = ConsulTallyRunner<int, int>.AttemptsBeforeTurn;

        var call = OneCall();
        await runner.RunAsync([call], TestContext.Current.CancellationToken);

        Assert.Equal($"/v1/session/destroy/{Id}", handler.Requests[^1].Target);
    }

    [Fact]
    public async Task RunAsync_WhenEveryTryIsStopped_DestroysTheTurnsSessionAndThrowsUnavailable()
    {
        var handler = new ConsulScriptedHandler(Created, ConsulScriptedAnswer.Applied, Destroyed);
        var runner = CreateRunner(handler, TakingTurns);
        runner.StopTries = int.MaxValue;

        var call = OneCall();

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await runner.RunAsync([call], TestContext.Current.CancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.Equal($"/v1/session/destroy/{Id}", handler.Requests[^1].Target);
    }

    [Fact]
    public async Task RunAsync_WhenTheAttemptsAreThreeOrFewer_TakesNoTurnAndSendsNoGuard()
    {
        var handler = new ConsulScriptedHandler();
        var runner = CreateRunner(handler, ConsulScriptedServers.MaxAttempts);
        runner.StopTries = ConsulScriptedServers.MaxAttempts - 1;

        var call = OneCall();
        await runner.RunAsync([call], TestContext.Current.CancellationToken);

        Assert.All(runner.Guards, guard => Assert.Null(guard));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task RunAsync_WhenNoCallWritesAKey_ThrowsInvalidOperation()
    {
        var handler = new ConsulScriptedHandler();
        var runner = CreateRunner(handler, TakingTurns);

        var noTarget = CallOf();

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await runner.RunAsync([noTarget], TestContext.Current.CancellationToken)
        );
    }

    #endregion

    private sealed class StoppingRunner(ConsulStore store, ConsulTurns turns)
        : ConsulTallyRunner<int, int>(store, turns, "_c")
    {
        public int StopTries { get; set; }

        public List<ConsulTxnKv?> Guards { get; } = [];

        protected override ValueTask<ConsulTallyResult<int>[]?> TryAsync(
            IReadOnlyList<ConsulTallyCall<int, int>> calls,
            ConsulTxnKv? turnGuard,
            CancellationToken cancellationToken
        )
        {
            Guards.Add(turnGuard);
            if (Guards.Count <= StopTries)
            {
                return ValueTask.FromResult<ConsulTallyResult<int>[]?>(null);
            }

            var results = new ConsulTallyResult<int>[calls.Count];

            return ValueTask.FromResult<ConsulTallyResult<int>[]?>(results);
        }
    }
}
