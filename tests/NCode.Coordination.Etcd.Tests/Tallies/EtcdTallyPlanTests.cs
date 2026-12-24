// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Tests.Servers;

namespace NCode.Coordination.Etcd.Tallies.Tests;

public sealed class EtcdTallyPlanTests
{
    private const long StoredCount = 5;

    private const long Limit = StoredCount;

    private const long CountAfterOneStep = StoredCount + 1;

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static TimeSpan Minute { get; } = TimeSpan.FromMinutes(1);

    private static TimeToLive Short { get; } = new(Minute);

    private static TimeSpan TwoMinutes { get; } = TimeSpan.FromMinutes(2);

    private static TimeToLive Long { get; } = new(TwoMinutes);

    private static EtcdTally CreateTally(string name, long count)
    {
        var key = Keyspace.CreateKey(name);
        var keys = EtcdTestScope.CreateKeys();
        var tally = new EtcdTally(key, keys, EtcdKeys.Counters);
        long? revision = count == 0 ? 0 : 3;
        tally.Store(count, revision);

        return tally;
    }

    private static EtcdTallyCall CreateCall(
        params IEnumerable<(EtcdTally Tally, long Amount, long Limit, TimeToLive TimeToLive)> steps
    )
    {
        var all = steps.ToList();
        var converted = all.Select(step => new EtcdTallyStep(
                step.Tally.Key,
                step.Amount,
                step.Limit,
                step.TimeToLive
            ))
            .ToArray();
        var call = new EtcdTallyCall(converted, CancellationToken.None);
        foreach (var step in all)
        {
            call.StepTallies.Add(step.Tally);
        }

        return call;
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_TwoCallsOnOneTally_GivesEachTheCountAfterItsOwnStep()
    {
        var tally = CreateTally("a", StoredCount);
        var first = CreateCall((tally, 1, long.MaxValue, Short));
        var second = CreateCall((tally, 10, long.MaxValue, Short));

        var plan = new EtcdTallyPlan([first, second]);

        Assert.Equal([CountAfterOneStep], plan.Results[0]?.Counts);
        Assert.Equal([16L], plan.Results[1]?.Counts);
        var change = Assert.Single(plan.Changes);
        Assert.Equal(16, change.Sum);
    }

    [Fact]
    public void Constructor_StepPastItsLimit_AppliesItAndStopsTheCall()
    {
        var first = CreateTally("a", StoredCount);
        var second = CreateTally("b", 0);
        var call = CreateCall((first, 1, Limit, Short), (second, 1, long.MaxValue, Short));

        var plan = new EtcdTallyPlan([call]);

        Assert.Equal([CountAfterOneStep], plan.Results[0]?.Counts);
        Assert.Equal(0, plan.Results[0]?.ExceededIndex);
        var change = Assert.Single(plan.Changes);
        Assert.Same(first, change.Tally);
        Assert.Equal(CountAfterOneStep, change.Sum);
    }

    [Fact]
    public void Constructor_StepThatReachesItsLimit_GoesOn()
    {
        var first = CreateTally("a", 4);
        var second = CreateTally("b", 0);
        var call = CreateCall((first, 1, Limit, Short), (second, 1, long.MaxValue, Short));

        var plan = new EtcdTallyPlan([call]);

        Assert.Equal([5L, 1L], plan.Results[0]?.Counts);
        Assert.Null(plan.Results[0]?.ExceededIndex);
    }

    [Fact]
    public void Constructor_CallPastItsLimit_LeavesTheNextCallToApply()
    {
        var tally = CreateTally("a", StoredCount);
        var first = CreateCall((tally, 1, Limit, Short));
        var second = CreateCall((tally, 1, long.MaxValue, Short));

        var plan = new EtcdTallyPlan([first, second]);

        Assert.Equal([7L], plan.Results[1]?.Counts);
        Assert.Null(plan.Results[1]?.ExceededIndex);
    }

    [Fact]
    public void Constructor_SumAtTheLargestCount_Applies()
    {
        var tally = CreateTally("a", long.MaxValue - 1);
        var call = CreateCall((tally, 1, long.MaxValue, Short));

        var plan = new EtcdTallyPlan([call]);

        Assert.Equal([long.MaxValue], plan.Results[0]?.Counts);
        Assert.True(plan.HasWrites);
    }

    [Fact]
    public void Constructor_SumPastTheLargestCount_HasNoResultAndNoWrite()
    {
        var tally = CreateTally("a", long.MaxValue);
        var call = CreateCall((tally, 1, long.MaxValue, Short));

        var plan = new EtcdTallyPlan([call]);

        Assert.Null(plan.Results[0]);
        Assert.False(plan.HasWrites);
    }

    [Fact]
    public void Constructor_LaterStepPastTheLargestCount_TakesTheEarlierStepsBack()
    {
        var first = CreateTally("a", StoredCount);
        var second = CreateTally("b", long.MaxValue);
        var failing = CreateCall(
            (first, 1, long.MaxValue, Short),
            (second, 1, long.MaxValue, Short)
        );

        var plan = new EtcdTallyPlan([failing]);

        Assert.Null(plan.Results[0]);
        Assert.False(plan.HasWrites);
    }

    [Fact]
    public void Constructor_CallAfterOneThatWasTakenBack_AppliesToTheCountBeforeIt()
    {
        var first = CreateTally("a", StoredCount);
        var second = CreateTally("b", long.MaxValue);
        var failing = CreateCall(
            (first, 1, long.MaxValue, Short),
            (second, 1, long.MaxValue, Short)
        );
        var next = CreateCall((first, 1, long.MaxValue, Short));

        var plan = new EtcdTallyPlan([failing, next]);

        Assert.Equal([CountAfterOneStep], plan.Results[1]?.Counts);
    }

    [Fact]
    public void Constructor_TwoStepsCreateATally_TakesTheTimeToLiveOfTheFirst()
    {
        var tally = CreateTally("a", 0);
        var first = CreateCall((tally, 1, long.MaxValue, Short));
        var second = CreateCall((tally, 1, long.MaxValue, Long));

        var plan = new EtcdTallyPlan([first, second]);

        var change = Assert.Single(plan.Changes);
        Assert.Same(Short, change.TimeToLive);
    }

    [Fact]
    public void Constructor_StepAfterOneThatWasTakenBack_TakesItsOwnTimeToLive()
    {
        var first = CreateTally("a", 0);
        var second = CreateTally("b", long.MaxValue);
        var failing = CreateCall(
            (first, 1, long.MaxValue, Short),
            (second, 1, long.MaxValue, Short)
        );
        var next = CreateCall((first, 1, long.MaxValue, Long));

        var plan = new EtcdTallyPlan([failing, next]);

        Assert.Same(Long, plan.Changes[0].TimeToLive);
    }

    #endregion
}
