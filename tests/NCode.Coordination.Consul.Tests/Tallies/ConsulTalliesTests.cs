// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Tallies.Tests;

public sealed class ConsulTalliesTests : IDisposable
{
    private const string PathA = "ncode-coordination/prod/ttcell/_c/ta/";

    private const string PathB = "ncode-coordination/prod/ttcell/_c/tb/";

    private const string PathC = "ncode-coordination/prod/ttcell/_c/tc/";

    private const string FailureMessage = "The group failed.";

    private static TimeSpan Wait { get; } = TimeSpan.FromSeconds(30);

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static Keyspace OtherKeyspace { get; } = new("prod", "ocell");

    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static ConsulTallyTarget TargetA { get; } = TargetOf(PathA);

    private static ConsulTallyTarget TargetB { get; } = TargetOf(PathB);

    private static ConsulTallyTarget TargetC { get; } = TargetOf(PathC);

    private static ConsulTallyTarget TargetOther { get; } = TargetOf(PathC, OtherKeyspace);

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private static ConsulTallyTarget TargetOf(string path, Keyspace? keyspace = null)
    {
        var key = (keyspace ?? Keyspace).CreateKey(path[^2..^1]);

        return new ConsulTallyTarget(key, path);
    }

    private ProbeRunner CreateRunner()
    {
        var time = new FakeTimeProvider(Start);
        var handler = new ConsulScriptedHandler();
        var store = ConsulScriptedServers.CreateStore(Scope, handler, time);
        var turns = ConsulScriptedServers.CreateTurns(store);

        return new ProbeRunner(store, turns);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullRunner_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulTallies<int, int>(null!, 1, 1)
        );

        Assert.Equal("runner", exception.ParamName);
    }

    #endregion

    #region AddAsync Tests

    [Fact]
    public async Task AddAsync_NullTargets_Throws()
    {
        var runner = CreateRunner();
        var tallies = new ConsulTallies<int, int>(runner, 4, 4);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await tallies.AddAsync(1, null!, TestContext.Current.CancellationToken)
        );

        Assert.Equal("targets", exception.ParamName);
    }

    [Fact]
    public async Task AddAsync_WhenNothingRuns_RunsTheCallAlone()
    {
        var runner = CreateRunner();
        runner.Release.SetResult();
        var tallies = new ConsulTallies<int, int>(runner, 4, 4);

        var result = await tallies.AddAsync(7, [TargetA], TestContext.Current.CancellationToken);

        Assert.Equal(7, result);
        Assert.Equal(
            [
                [7],
            ],
            runner.Groups
        );
    }

    [Fact]
    public async Task AddAsync_WhenAGroupRuns_TheCallsThatArriveShareTheNextGroup()
    {
        var runner = CreateRunner();
        var tallies = new ConsulTallies<int, int>(runner, 4, 4);
        var first = tallies.AddAsync(1, [TargetA], TestContext.Current.CancellationToken).AsTask();
        await runner.Started.Task.WaitAsync(Wait, TestContext.Current.CancellationToken);
        var second = tallies.AddAsync(2, [TargetB], TestContext.Current.CancellationToken).AsTask();
        var third = tallies.AddAsync(3, [TargetC], TestContext.Current.CancellationToken).AsTask();

        runner.Release.SetResult();
        await Task.WhenAll(first, second, third)
            .WaitAsync(Wait, TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                [1],
                [2, 3],
            ],
            runner.Groups
        );
    }

    [Fact]
    public async Task AddAsync_WhenAKeyHasAsManyCallsAsTheLimit_TheyShareAGroup()
    {
        var runner = CreateRunner();
        var tallies = new ConsulTallies<int, int>(runner, 4, 2);
        var first = tallies.AddAsync(1, [TargetA], TestContext.Current.CancellationToken).AsTask();
        await runner.Started.Task.WaitAsync(Wait, TestContext.Current.CancellationToken);
        var second = tallies.AddAsync(2, [TargetB], TestContext.Current.CancellationToken).AsTask();
        var third = tallies.AddAsync(3, [TargetB], TestContext.Current.CancellationToken).AsTask();

        runner.Release.SetResult();
        await Task.WhenAll(first, second, third)
            .WaitAsync(Wait, TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                [1],
                [2, 3],
            ],
            runner.Groups
        );
    }

    [Fact]
    public async Task AddAsync_WhenAKeyHasOneCallMoreThanTheLimit_TheLastCallWaitsForTheNextGroup()
    {
        var runner = CreateRunner();
        var tallies = new ConsulTallies<int, int>(runner, 4, 2);
        var first = tallies.AddAsync(1, [TargetA], TestContext.Current.CancellationToken).AsTask();
        await runner.Started.Task.WaitAsync(Wait, TestContext.Current.CancellationToken);
        var second = tallies.AddAsync(2, [TargetB], TestContext.Current.CancellationToken).AsTask();
        var third = tallies.AddAsync(3, [TargetB], TestContext.Current.CancellationToken).AsTask();
        var fourth = tallies.AddAsync(4, [TargetB], TestContext.Current.CancellationToken).AsTask();

        runner.Release.SetResult();
        await Task.WhenAll(first, second, third, fourth)
            .WaitAsync(Wait, TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                [1],
                [2, 3],
                [4],
            ],
            runner.Groups
        );
    }

    [Fact]
    public async Task AddAsync_WhenAGroupHoldsAsManyKeysAsTheLimit_TheyShareAGroup()
    {
        var runner = CreateRunner();
        var tallies = new ConsulTallies<int, int>(runner, 2, 4);
        var first = tallies.AddAsync(1, [TargetA], TestContext.Current.CancellationToken).AsTask();
        await runner.Started.Task.WaitAsync(Wait, TestContext.Current.CancellationToken);
        var second = tallies.AddAsync(2, [TargetA], TestContext.Current.CancellationToken).AsTask();
        var third = tallies.AddAsync(3, [TargetB], TestContext.Current.CancellationToken).AsTask();

        runner.Release.SetResult();
        await Task.WhenAll(first, second, third)
            .WaitAsync(Wait, TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                [1],
                [2, 3],
            ],
            runner.Groups
        );
    }

    [Fact]
    public async Task AddAsync_WhenAGroupWouldHoldOneKeyMoreThanTheLimit_TheCallWaitsForTheNextGroup()
    {
        var runner = CreateRunner();
        var tallies = new ConsulTallies<int, int>(runner, 2, 4);
        var first = tallies.AddAsync(1, [TargetA], TestContext.Current.CancellationToken).AsTask();
        await runner.Started.Task.WaitAsync(Wait, TestContext.Current.CancellationToken);
        var second = tallies.AddAsync(2, [TargetA], TestContext.Current.CancellationToken).AsTask();
        var third = tallies.AddAsync(3, [TargetB], TestContext.Current.CancellationToken).AsTask();
        var fourth = tallies.AddAsync(4, [TargetC], TestContext.Current.CancellationToken).AsTask();

        runner.Release.SetResult();
        await Task.WhenAll(first, second, third, fourth)
            .WaitAsync(Wait, TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                [1],
                [2, 3],
                [4],
            ],
            runner.Groups
        );
    }

    [Fact]
    public async Task AddAsync_WhenCallsWriteKeysOfTwoKeyspaces_TheyDoNotShareAGroup()
    {
        var runner = CreateRunner();
        var tallies = new ConsulTallies<int, int>(runner, 4, 4);
        var first = tallies.AddAsync(1, [TargetA], TestContext.Current.CancellationToken).AsTask();
        await runner.Started.Task.WaitAsync(Wait, TestContext.Current.CancellationToken);
        var second = tallies.AddAsync(2, [TargetB], TestContext.Current.CancellationToken).AsTask();
        var third = tallies
            .AddAsync(3, [TargetOther], TestContext.Current.CancellationToken)
            .AsTask();

        runner.Release.SetResult();
        await Task.WhenAll(first, second, third)
            .WaitAsync(Wait, TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                [1],
                [2],
                [3],
            ],
            runner.Groups
        );
    }

    [Fact]
    public async Task AddAsync_WhenTheGroupFails_FailsEachCallOfTheGroup()
    {
        var runner = CreateRunner();
        runner.FailFirst = true;
        var tallies = new ConsulTallies<int, int>(runner, 4, 4);
        var first = tallies.AddAsync(1, [TargetA], TestContext.Current.CancellationToken).AsTask();
        await runner.Started.Task.WaitAsync(Wait, TestContext.Current.CancellationToken);
        var second = tallies.AddAsync(2, [TargetB], TestContext.Current.CancellationToken).AsTask();
        var third = tallies.AddAsync(3, [TargetC], TestContext.Current.CancellationToken).AsTask();

        runner.Release.SetResult();

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => first);
        Assert.Equal(FailureMessage, failure.Message);
        var secondResult = await second.WaitAsync(Wait, TestContext.Current.CancellationToken);
        var thirdResult = await third.WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.Equal(2, secondResult);
        Assert.Equal(3, thirdResult);
    }

    [Fact]
    public async Task AddAsync_WhenACallCancelsBeforeItsGroupRuns_TheGroupLeavesItOut()
    {
        var runner = CreateRunner();
        var tallies = new ConsulTallies<int, int>(runner, 4, 4);
        var first = tallies.AddAsync(1, [TargetA], TestContext.Current.CancellationToken).AsTask();
        await runner.Started.Task.WaitAsync(Wait, TestContext.Current.CancellationToken);
        using var source = new CancellationTokenSource();
        var second = tallies.AddAsync(2, [TargetB], source.Token).AsTask();
        var third = tallies.AddAsync(3, [TargetC], TestContext.Current.CancellationToken).AsTask();
        await source.CancelAsync();

        runner.Release.SetResult();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        await Task.WhenAll(first, third).WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.Equal(
            [
                [1],
                [3],
            ],
            runner.Groups
        );
    }

    [Fact]
    public async Task AddAsync_WhenACallCancelsWhileItsGroupRuns_StopsItsWaitAndLetsTheGroupFinish()
    {
        var runner = CreateRunner();
        var tallies = new ConsulTallies<int, int>(runner, 4, 4);
        using var source = new CancellationTokenSource();
        var first = tallies.AddAsync(1, [TargetA], source.Token).AsTask();
        var second = tallies.AddAsync(2, [TargetB], TestContext.Current.CancellationToken).AsTask();
        await runner.Started.Task.WaitAsync(Wait, TestContext.Current.CancellationToken);

        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        runner.Release.SetResult();
        var secondResult = await second.WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.Equal(2, secondResult);
        Assert.Equal(1, runner.Groups[0][0]);
    }

    [Fact]
    public async Task AddAsync_WhenTheTokenIsCanceledBeforeTheCall_Throws()
    {
        var runner = CreateRunner();
        runner.Release.SetResult();
        var tallies = new ConsulTallies<int, int>(runner, 4, 4);
        using var source = new CancellationTokenSource();
        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await tallies.AddAsync(1, [TargetA], source.Token)
        );
    }

    #endregion

    private sealed class ProbeRunner(ConsulStore store, ConsulTurns turns)
        : ConsulTallyRunner<int, int>(store, turns, "_c")
    {
        private int Runs { get; set; }

        public TaskCompletionSource Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool FailFirst { get; set; }

        public List<int[]> Groups { get; } = [];

        protected override async ValueTask<ConsulTallyResult<int>[]?> TryAsync(
            IReadOnlyList<ConsulTallyCall<int, int>> calls,
            ConsulTxnKv? turnGuard,
            CancellationToken cancellationToken
        )
        {
            var run = Runs++;
            var inputs = new int[calls.Count];
            var results = new ConsulTallyResult<int>[calls.Count];
            for (var position = 0; position < calls.Count; position++)
            {
                inputs[position] = calls[position].Input;
                results[position] = new ConsulTallyResult<int> { Result = inputs[position] };
            }

            Groups.Add(inputs);
            if (run == 0)
            {
                Started.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
                if (FailFirst)
                {
                    throw new InvalidOperationException(FailureMessage);
                }
            }

            return results;
        }
    }
}
