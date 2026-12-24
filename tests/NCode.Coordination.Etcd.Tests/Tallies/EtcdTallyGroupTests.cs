// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Tests.Servers;

namespace NCode.Coordination.Etcd.Tallies.Tests;

public sealed class EtcdTallyGroupTests
{
    private const long StoredCount = 1;

    private const long StoredRevision = 3;

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static EtcdTally CreateTally(string name)
    {
        var key = Keyspace.CreateKey(name);
        var keys = EtcdTestScope.CreateKeys();

        return new EtcdTally(key, keys, EtcdKeys.Counters);
    }

    private static EtcdTallyCall CreateCall(params IEnumerable<EtcdTally> tallies)
    {
        var call = new EtcdTallyCall([], CancellationToken.None);
        call.Tallies.AddRange(tallies);

        return call;
    }

    private static EtcdTallyGroup CreateGroup(int tallies)
    {
        var group = new EtcdTallyGroup();
        for (var number = 0; number < tallies; number++)
        {
            var tally = CreateTally($"held-{number}");
            var call = CreateCall(tally);
            group.Add(call);
        }

        return group;
    }

    #region Add Tests

    [Fact]
    public void Add_TwoCallsOnOneTally_HoldsTheTallyOnce()
    {
        var group = new EtcdTallyGroup();
        var tally = CreateTally("a");
        var first = CreateCall(tally);
        var second = CreateCall(tally);

        group.Add(first);
        group.Add(second);

        Assert.Equal([first, second], group.Calls);
        Assert.Equal([tally], group.Tallies);
        Assert.Same(group, tally.Group);
    }

    #endregion

    #region HasRoomFor Tests

    [Fact]
    public void HasRoomFor_TheLastTallyThatFits_ReturnsTrue()
    {
        var group = CreateGroup(EtcdTallyGroup.MaxTallies - 1);
        var tally = CreateTally("a");
        var call = CreateCall(tally);

        var hasRoom = group.HasRoomFor(call, long.MaxValue);

        Assert.True(hasRoom);
    }

    [Fact]
    public void HasRoomFor_OneTallyTooMany_ReturnsFalse()
    {
        var group = CreateGroup(EtcdTallyGroup.MaxTallies);
        var tally = CreateTally("a");
        var call = CreateCall(tally);

        var hasRoom = group.HasRoomFor(call, long.MaxValue);

        Assert.False(hasRoom);
    }

    [Fact]
    public void HasRoomFor_TheTalliesOfAFullGroup_ReturnsTrue()
    {
        var group = CreateGroup(EtcdTallyGroup.MaxTallies);
        var call = CreateCall(group.Tallies[0]);

        var hasRoom = group.HasRoomFor(call, 1);

        Assert.True(hasRoom);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void HasRoomFor_BytesAroundTheLimit_IsTrueUpToTheLimit(int bytesPastLimit, bool expected)
    {
        var group = CreateGroup(1);
        var tally = CreateTally("a");
        var call = CreateCall(tally);
        var bytes = group.Tallies[0].RequestBytes + tally.RequestBytes;

        var hasRoom = group.HasRoomFor(call, bytes - bytesPastLimit);

        Assert.Equal(expected, hasRoom);
    }

    #endregion

    #region IsKnown Property Tests

    [Fact]
    public void IsKnown_EveryCountKnown_ReturnsTrue()
    {
        var group = CreateGroup(2);
        group.Tallies[0].Store(StoredCount, StoredRevision);
        group.Tallies[1].Store(StoredCount, StoredRevision);

        Assert.True(group.IsKnown);
    }

    [Fact]
    public void IsKnown_OneCountUnknown_ReturnsFalse()
    {
        var group = CreateGroup(2);
        group.Tallies[0].Store(StoredCount, StoredRevision);

        Assert.False(group.IsKnown);
    }

    #endregion

    #region Forget Tests

    [Fact]
    public void Forget_KnownCounts_LeavesEachUnknown()
    {
        var group = CreateGroup(2);
        group.Tallies[0].Store(StoredCount, StoredRevision);
        group.Tallies[1].Store(StoredCount, StoredRevision);

        group.Forget();

        Assert.All(group.Tallies, tally => Assert.False(tally.IsKnown));
    }

    #endregion
}
