// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Values;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Tallies.Tests;

public sealed class EtcdTallyRequestsTests
{
    private const long Lease = 171;

    private const long TurnRevision = 40;

    private const long StoredCount = 5;

    private const long StoredRevision = 3;

    private const long LoadedCount = 7;

    private const long LoadedRevision = 9;

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static TimeSpan Minute { get; } = TimeSpan.FromMinutes(1);

    private static TimeToLive TimeToLive { get; } = new(Minute);

    private static Dictionary<long, long> Leases { get; } = new() { [60] = Lease };

    private static byte[] FirstTurn { get; } = "first-turn/"u8.ToArray();

    private static byte[] SecondTurn { get; } = "second-turn/"u8.ToArray();

    private static EtcdTally CreateTally(string name, long count, long revision)
    {
        var key = Keyspace.CreateKey(name);
        var keys = EtcdTestScope.CreateKeys();
        var tally = new EtcdTally(key, keys, EtcdKeys.Counters);
        tally.Store(count, revision);

        return tally;
    }

    private static EtcdTallyPlan CreatePlan(long limit, params IEnumerable<EtcdTally> tallies)
    {
        var all = tallies.ToList();
        var steps = all.Select(tally => new EtcdTallyStep(tally.Key, 1, limit, TimeToLive))
            .ToArray();
        var call = new EtcdTallyCall(steps, CancellationToken.None);
        call.StepTallies.AddRange(all);

        return new EtcdTallyPlan([call]);
    }

    private static void AssertRange(byte[] key, EtcdRequestOp operation)
    {
        Assert.NotNull(operation.RequestRange);
        Assert.Equal(key, operation.RequestRange.Key);
        Assert.Null(operation.RequestRange.RangeEnd);
        Assert.False(operation.RequestRange.KeysOnly);
    }

    private static void AssertTurnRange(EtcdTally tally, EtcdRequestOp operation)
    {
        Assert.NotNull(operation.RequestRange);
        Assert.Equal(tally.TurnsStart, operation.RequestRange.Key);
        Assert.Equal(tally.TurnsEnd, operation.RequestRange.RangeEnd);
        Assert.True(operation.RequestRange.KeysOnly);
    }

    private static void AssertTurnPut(byte[] name, EtcdRequestOp operation)
    {
        Assert.NotNull(operation.RequestPut);
        Assert.Equal(name, operation.RequestPut.Key);
        var marker = EtcdStates.WriteMarker();
        Assert.Equal(marker, operation.RequestPut.Value);
        Assert.Equal(Lease, operation.RequestPut.Lease);
    }

    #region Read Tests

    [Fact]
    public void Read_TwoTallies_ReadsEachInOrder()
    {
        var first = CreateTally("a", 0, 0);
        var second = CreateTally("b", 0, 0);

        var request = EtcdTallyRequests.Read([first, second]);

        Assert.Empty(request.Compare);
        Assert.Collection(
            request.Success,
            operation => AssertRange(first.Name, operation),
            operation => AssertRange(second.Name, operation)
        );
        Assert.Empty(request.Failure);
    }

    #endregion

    #region Write Tests

    [Fact]
    public void Write_StoredTally_PutsTheSumAndKeepsItsLease()
    {
        var tally = CreateTally("a", StoredCount, StoredRevision);
        var plan = CreatePlan(long.MaxValue, tally);

        var request = EtcdTallyRequests.Write([tally], plan, Leases, null);

        var operation = Assert.Single(request.Success);
        Assert.NotNull(operation.RequestPut);
        Assert.Equal(tally.Name, operation.RequestPut.Key);
        var state = EtcdStates.Read(operation.RequestPut.Value);
        Assert.Equal(StoredCount + 1, state.Count);
        Assert.True(operation.RequestPut.IgnoreLease);
        Assert.Equal(0, operation.RequestPut.Lease);
    }

    [Fact]
    public void Write_AbsentTally_PutsTheSumWithTheLeaseOfItsTimeToLive()
    {
        var tally = CreateTally("a", 0, 0);
        var plan = CreatePlan(long.MaxValue, tally);

        var request = EtcdTallyRequests.Write([tally], plan, Leases, null);

        var operation = Assert.Single(request.Success);
        Assert.NotNull(operation.RequestPut);
        var state = EtcdStates.Read(operation.RequestPut.Value);
        Assert.Equal(1, state.Count);
        Assert.False(operation.RequestPut.IgnoreLease);
        Assert.Equal(Lease, operation.RequestPut.Lease);
    }

    [Fact]
    public void Write_NoTurn_HoldsWhileTheTallyIsUnchangedAndNoTurnWaits()
    {
        var tally = CreateTally("a", StoredCount, StoredRevision);
        var plan = CreatePlan(long.MaxValue, tally);

        var request = EtcdTallyRequests.Write([tally], plan, Leases, null);

        Assert.Collection(
            request.Compare,
            compare =>
            {
                Assert.Equal(EtcdCompare.Targets.Mod, compare.Target);
                Assert.Equal(EtcdCompare.Results.Equal, compare.Result);
                Assert.Equal(tally.Name, compare.Key);
                Assert.Equal(StoredRevision, compare.ModRevision);
            },
            compare =>
            {
                Assert.Equal(EtcdCompare.Targets.Create, compare.Target);
                Assert.Equal(EtcdCompare.Results.Equal, compare.Result);
                Assert.Equal(tally.TurnsStart, compare.Key);
                Assert.Equal(tally.TurnsEnd, compare.RangeEnd);
                Assert.Equal(0, compare.CreateRevision);
            }
        );
    }

    [Fact]
    public void Write_Turn_HoldsWhileTheTurnIsPresentAndDeletesIt()
    {
        var tally = CreateTally("a", StoredCount, StoredRevision);
        var plan = CreatePlan(long.MaxValue, tally);
        var turn = new EtcdTurn([FirstTurn], TurnRevision);

        var request = EtcdTallyRequests.Write([tally], plan, Leases, turn);

        Assert.Equal(2, request.Compare.Length);
        Assert.Equal(tally.Name, request.Compare[0].Key);
        Assert.Equal(EtcdCompare.Targets.Create, request.Compare[1].Target);
        Assert.Equal(FirstTurn, request.Compare[1].Key);
        Assert.Equal(TurnRevision, request.Compare[1].CreateRevision);
        Assert.Equal(2, request.Success.Length);
        Assert.Equal(tally.Name, request.Success[0].RequestPut?.Key);
        Assert.Equal(FirstTurn, request.Success[1].RequestDeleteRange?.Key);
    }

    [Fact]
    public void Write_TallyPastItsLimitAndOneNoStepReached_ReadsBothAgainWhenItFails()
    {
        var first = CreateTally("a", StoredCount, StoredRevision);
        var second = CreateTally("b", StoredCount, StoredRevision);
        var plan = CreatePlan(StoredCount, first, second);

        var request = EtcdTallyRequests.Write([first, second], plan, Leases, null);

        var operation = Assert.Single(request.Success);
        Assert.Equal(first.Name, operation.RequestPut?.Key);
        Assert.Collection(
            request.Failure,
            failure => AssertRange(first.Name, failure),
            failure => AssertRange(second.Name, failure)
        );
    }

    #endregion

    #region Join Tests

    [Fact]
    public void Join_TwoTallies_PutsTheTurnsThenReadsTheTurnsAndTheTallies()
    {
        var first = CreateTally("a", 0, 0);
        var second = CreateTally("b", 0, 0);

        var request = EtcdTallyRequests.Join([first, second], [FirstTurn, SecondTurn], Lease);

        Assert.Empty(request.Compare);
        Assert.Collection(
            request.Success,
            operation => AssertTurnPut(FirstTurn, operation),
            operation => AssertTurnPut(SecondTurn, operation),
            operation => AssertTurnRange(first, operation),
            operation => AssertTurnRange(second, operation),
            operation => AssertRange(first.Name, operation),
            operation => AssertRange(second.Name, operation)
        );
    }

    [Fact]
    public void Join_TheMostTalliesOfAGroup_StaysWithinTheOperationsOfATransaction()
    {
        const int maxOperations = 128;
        List<EtcdTally> tallies = [];
        for (var number = 0; number < EtcdTallyGroup.MaxTallies; number++)
        {
            var tally = CreateTally($"a-{number}", 0, 0);
            tallies.Add(tally);
        }

        var names = tallies.Select(tally => tally.Name).ToArray();

        var request = EtcdTallyRequests.Join(tallies, names, Lease);

        Assert.InRange(request.Success.Length, 1, maxOperations);
    }

    #endregion

    #region Look Tests

    [Fact]
    public void Look_TwoTallies_ReadsTheTurnsThenTheTallies()
    {
        var first = CreateTally("a", 0, 0);
        var second = CreateTally("b", 0, 0);

        var request = EtcdTallyRequests.Look([first, second]);

        Assert.Empty(request.Compare);
        Assert.Collection(
            request.Success,
            operation => AssertTurnRange(first, operation),
            operation => AssertTurnRange(second, operation),
            operation => AssertRange(first.Name, operation),
            operation => AssertRange(second.Name, operation)
        );
    }

    #endregion

    #region Leave Tests

    [Fact]
    public void Leave_TwoNames_DeletesEach()
    {
        var request = EtcdTallyRequests.Leave([FirstTurn, SecondTurn]);

        Assert.Empty(request.Compare);
        Assert.Collection(
            request.Success,
            operation => Assert.Equal(FirstTurn, operation.RequestDeleteRange?.Key),
            operation => Assert.Equal(SecondTurn, operation.RequestDeleteRange?.Key)
        );
    }

    #endregion

    #region Load Tests

    [Fact]
    public void Load_ResultsBeforeTheTallies_ReadsTheLastRanges()
    {
        var tally = CreateTally("a", 0, 0);
        var value = EtcdStates.Write(tally.Key, LoadedCount);
        var stored = new EtcdKeyValue { Value = value, ModRevision = LoadedRevision };
        var range = new EtcdRangeResponse { Kvs = [stored] };
        var response = new EtcdTxnResponse
        {
            Responses = [new EtcdResponseOp(), new EtcdResponseOp { ResponseRange = range }],
        };

        EtcdTallyRequests.Load(response, [tally]);

        Assert.Equal(LoadedCount, tally.Count);
        Assert.Equal(LoadedRevision, tally.Revision);
    }

    #endregion

    #region RangeAt Tests

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public void RangeAt_NoRangeAtTheIndex_ThrowsUnavailable(int index)
    {
        var response = new EtcdTxnResponse { Responses = [new EtcdResponseOp()] };

        var exception = Assert.Throws<CoordinationException>(() =>
            EtcdTallyRequests.RangeAt(response, index)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdTallyRequests.MissingRangeMessage, exception.Message);
    }

    #endregion
}
