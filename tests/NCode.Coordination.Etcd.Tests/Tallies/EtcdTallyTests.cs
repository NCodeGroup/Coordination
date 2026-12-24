// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Values;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Tallies.Tests;

public sealed class EtcdTallyTests
{
    private const int TallyNamesInAWrite = 3;

    private const int TurnNamesInAWrite = 2;

    private const int TurnNamesOfSlack = 3;

    private const long LoadedCount = 7;

    private const long LoadedRevision = 3;

    private const long StoredCount = 8;

    private const long StoredRevision = 4;

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static CoordinationKey Key { get; } = Keyspace.CreateKey("a");

    private static EtcdKeys Keys { get; } = EtcdTestScope.CreateKeys();

    private static EtcdTally CreateTally() => new(Key, Keys, EtcdKeys.Counters);

    #region Constructor Tests

    [Fact]
    public void Constructor_NullKey_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdTally(null!, Keys, EtcdKeys.Counters)
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullKeys_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdTally(Key, null!, EtcdKeys.Counters)
        );

        Assert.Equal("keys", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullTag_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new EtcdTally(Key, Keys, null!));

        Assert.Equal("tag", exception.ParamName);
    }

    #endregion

    #region Name Property Tests

    [Fact]
    public void Name_CounterKey_IsTheCountersKey()
    {
        var tally = CreateTally();

        var expected = Keys.ForKey(Key, EtcdKeys.Counters);
        Assert.Equal(expected, tally.Name);
    }

    #endregion

    #region TurnName Tests

    [Fact]
    public void TurnName_Token_LiesInTheRangeOfTheTurns()
    {
        var tally = CreateTally();
        KeySegment token = new EtcdRandomTokens().NextOwnerToken();

        var name = tally.TurnName(token);

        var afterStart = name.AsSpan().SequenceCompareTo(tally.TurnsStart);
        var beforeEnd = name.AsSpan().SequenceCompareTo(tally.TurnsEnd);
        Assert.True(afterStart > 0);
        Assert.True(beforeEnd < 0);
    }

    [Fact]
    public void TurnName_Token_LeavesTheCounterOutOfTheRangeOfTheTurns()
    {
        var tally = CreateTally();

        var beforeStart = tally.Name.AsSpan().SequenceCompareTo(tally.TurnsStart);

        Assert.True(beforeStart < 0);
    }

    #endregion

    #region RequestBytes Property Tests

    [Fact]
    public void RequestBytes_Tally_CoversTheNamesAndTheLongestValueOfAWrite()
    {
        var tally = CreateTally();
        KeySegment token = new EtcdRandomTokens().NextOwnerToken();
        var turn = tally.TurnName(token);
        var value = EtcdStates.Write(Key, long.MaxValue);

        // A write in a turn compares, puts and reads the tally, and compares and deletes the turn.
        var write =
            (TallyNamesInAWrite * tally.Name.Length)
            + (TurnNamesInAWrite * turn.Length)
            + value.Length;

        Assert.InRange(tally.RequestBytes, write, write + (TurnNamesOfSlack * turn.Length));
    }

    #endregion

    #region Load Tests

    [Fact]
    public void Load_StoredCount_KnowsTheCount()
    {
        var tally = CreateTally();
        var value = EtcdStates.Write(Key, LoadedCount);
        var stored = new EtcdKeyValue { Value = value, ModRevision = LoadedRevision };

        tally.Load(stored);

        Assert.True(tally.IsKnown);
        Assert.Equal(LoadedCount, tally.Count);
        Assert.Equal(LoadedRevision, tally.Revision);
    }

    [Fact]
    public void Load_Absent_KnowsACountOfZero()
    {
        var tally = CreateTally();
        tally.Store(LoadedCount, LoadedRevision);

        tally.Load(null);

        Assert.True(tally.IsKnown);
        Assert.Equal(0, tally.Count);
        Assert.Equal(0, tally.Revision);
    }

    #endregion

    #region Store Tests

    [Fact]
    public void Store_Revision_KnowsTheCount()
    {
        var tally = CreateTally();

        tally.Store(StoredCount, StoredRevision);

        Assert.True(tally.IsKnown);
        Assert.Equal(StoredCount, tally.Count);
        Assert.Equal(StoredRevision, tally.Revision);
    }

    [Fact]
    public void Store_NoRevision_LeavesTheCountUnknown()
    {
        var tally = CreateTally();

        tally.Store(StoredCount, null);

        Assert.False(tally.IsKnown);
    }

    #endregion

    #region Forget Tests

    [Fact]
    public void Forget_KnownCount_LeavesTheCountUnknown()
    {
        var tally = CreateTally();
        tally.Store(StoredCount, StoredRevision);

        tally.Forget();

        Assert.False(tally.IsKnown);
    }

    #endregion
}
