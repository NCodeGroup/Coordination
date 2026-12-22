// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Text;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Ownership.Tests;

public sealed class ConsulSemaphoreReadTests
{
    private const string OwnKeys = "ncode-coordination/prod/ttcell/_m/tsem/_";

    private const string CapacityPath = "ncode-coordination/prod/ttcell/_m/tsem/_capacity/";

    private const string FirstSlotPath = "ncode-coordination/prod/ttcell/_m/tsem/_0/";

    private const string SecondSlotPath = "ncode-coordination/prod/ttcell/_m/tsem/_1/";

    private const string SessionText = "0ddbea7d-4e4a-8513-5874-b4f82890d678";

    private const long Now = 1_767_225_600_000;

    private const ulong NoDeadline = 0;

    private const ulong PastDeadline = 1_767_225_599_000;

    private const ulong EarlierDeadline = 1_767_225_660_000;

    private const ulong LaterDeadline = 1_767_229_200_000;

    private const int Capacity = 2;

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static CoordinationKey Resource { get; } = Keyspace.CreateKey("sem");

    private static ConsulKvEntry CapacityKey { get; } =
        new() { Key = CapacityPath, Value = ConsulStates.WriteCount(Resource, Capacity) };

    private static ConsulKvEntry SlotAt(string path, ulong deadline) =>
        new() { Key = path, Flags = deadline };

    private static ConsulKvEntry HeldSlotAt(string path) =>
        new() { Key = path, Session = SessionText };

    private static ConsulSemaphoreRead ReadOf(params ConsulKvEntry[] entries)
    {
        var all = ImmutableArray.Create(entries);
        var found = new ConsulKvRead(all, 0);

        return ConsulSemaphoreRead.Of(found, OwnKeys, Now);
    }

    private static void AssertUnreadable(CoordinationException exception)
    {
        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(ConsulStates.UnreadableMessage, exception.Message);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullLive_Throws()
    {
        Dictionary<int, ConsulKvEntry> expired = [];

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulSemaphoreRead(null!, expired)
        );

        Assert.Equal("live", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullExpired_Throws()
    {
        Dictionary<int, ConsulKvEntry> live = [];

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulSemaphoreRead(live, null!)
        );

        Assert.Equal("expired", exception.ParamName);
    }

    #endregion

    #region SlotName Tests

    [Fact]
    public void SlotName_Slot_IsItsInvariantDecimal()
    {
        var name = ConsulSemaphoreRead.SlotName(1_023);

        Assert.Equal("1023", name);
    }

    #endregion

    #region Of Tests

    [Fact]
    public void Of_NullFound_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulSemaphoreRead.Of(null!, OwnKeys, Now)
        );

        Assert.Equal("found", exception.ParamName);
    }

    [Fact]
    public void Of_NullOwnKeys_Throws()
    {
        var found = new ConsulKvRead([], 0);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulSemaphoreRead.Of(found, null!, Now)
        );

        Assert.Equal("ownKeys", exception.ParamName);
    }

    [Fact]
    public void Of_NoKey_HasNoCapacityKey()
    {
        var read = ReadOf();

        Assert.Null(read.CapacityKey);
    }

    [Fact]
    public void Of_NoKey_HasNoCapacity()
    {
        var read = ReadOf();

        Assert.Equal(0, read.Capacity);
    }

    [Fact]
    public void Of_KeyOfTheCapacity_KeepsTheKey()
    {
        var read = ReadOf(CapacityKey);

        Assert.Same(CapacityKey, read.CapacityKey);
    }

    [Fact]
    public void Of_KeyOfTheCapacity_ReadsItsCapacity()
    {
        var read = ReadOf(CapacityKey);

        Assert.Equal(Capacity, read.Capacity);
    }

    [Fact]
    public void Of_SlotBeforeItsDeadline_CountsItAsLiveAndNotExpired()
    {
        var slot = SlotAt(FirstSlotPath, LaterDeadline);

        var read = ReadOf(CapacityKey, slot);

        var expired = read.ExpiredAt(0);
        Assert.Equal(1, read.LiveCount);
        Assert.Null(expired);
    }

    [Fact]
    public void Of_SlotPastItsDeadline_KeepsItAsExpiredAndNotLive()
    {
        var slot = SlotAt(FirstSlotPath, PastDeadline);

        var read = ReadOf(CapacityKey, slot);

        var expired = read.ExpiredAt(0);
        Assert.Equal(0, read.LiveCount);
        Assert.Same(slot, expired);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("ncode-coordination/prod/ttcell/_m/tsem/_")]
    [InlineData("ncode-coordination/prod/ttcell/_m/tother/_0/")]
    [InlineData("ncode-coordination/prod/ttcell/_m/tsem/_0")]
    [InlineData("ncode-coordination/prod/ttcell/_m/tsem/_01/")]
    [InlineData("ncode-coordination/prod/ttcell/_m/tsem/_1024/")]
    [InlineData("ncode-coordination/prod/ttcell/_m/tsem/_x/")]
    public void Of_KeyTheProviderDoesNotWriteForASemaphore_ThrowsUnavailableNotAppliedWithTheUnreadableMessage(
        string? path
    )
    {
        var entry = new ConsulKvEntry { Key = path };

        var exception = Assert.Throws<CoordinationException>(() => ReadOf(entry));

        AssertUnreadable(exception);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"v":1,"key":[{"t":"sem"}],"count":0}""")]
    [InlineData("""{"v":1,"key":[{"t":"sem"}],"count":1025}""")]
    public void Of_CapacityTheProviderDidNotWrite_ThrowsUnavailableNotAppliedWithTheUnreadableMessage(
        string text
    )
    {
        var value = Encoding.UTF8.GetBytes(text);
        var entry = new ConsulKvEntry { Key = CapacityPath, Value = value };

        var exception = Assert.Throws<CoordinationException>(() => ReadOf(entry));

        AssertUnreadable(exception);
    }

    #endregion

    #region HeldBy Tests

    [Fact]
    public void HeldBy_SessionOfALiveSlot_ReturnsTheSlotAndItsKey()
    {
        var first = SlotAt(FirstSlotPath, LaterDeadline);
        var second = HeldSlotAt(SecondSlotPath);
        var read = ReadOf(CapacityKey, first, second);

        var held = read.HeldBy(SessionText);

        Assert.Equal((1, second), held);
    }

    [Fact]
    public void HeldBy_SessionOfNoSlot_ReturnsNull()
    {
        var first = SlotAt(FirstSlotPath, LaterDeadline);
        var read = ReadOf(CapacityKey, first);

        var slot = read.HeldBy(SessionText);

        Assert.Null(slot);
    }

    #endregion

    #region ExpiredAt Tests

    [Fact]
    public void ExpiredAt_SlotWithoutAnExpiredKey_ReturnsNull()
    {
        var first = SlotAt(FirstSlotPath, LaterDeadline);
        var read = ReadOf(CapacityKey, first);

        var slot = read.ExpiredAt(0);

        Assert.Null(slot);
    }

    #endregion

    #region LowestFree Tests

    [Fact]
    public void LowestFree_FirstSlotLive_ReturnsTheSecond()
    {
        var first = SlotAt(FirstSlotPath, LaterDeadline);
        var read = ReadOf(CapacityKey, first);

        var slot = read.LowestFree(Capacity);

        Assert.Equal(1, slot);
    }

    [Fact]
    public void LowestFree_FirstSlotPastItsDeadline_ReturnsTheFirst()
    {
        var first = SlotAt(FirstSlotPath, PastDeadline);
        var second = SlotAt(SecondSlotPath, LaterDeadline);
        var read = ReadOf(CapacityKey, first, second);

        var slot = read.LowestFree(Capacity);

        Assert.Equal(0, slot);
    }

    [Fact]
    public void LowestFree_EverySlotLive_ReturnsNull()
    {
        var first = SlotAt(FirstSlotPath, LaterDeadline);
        var second = HeldSlotAt(SecondSlotPath);
        var read = ReadOf(CapacityKey, first, second);

        var slot = read.LowestFree(Capacity);

        Assert.Null(slot);
    }

    #endregion

    #region HeldUntil Tests

    [Fact]
    public void HeldUntil_NoKeyOfTheCapacity_ReturnsNull()
    {
        var read = ReadOf();

        var until = read.HeldUntil();

        Assert.Null(until);
    }

    [Fact]
    public void HeldUntil_FewerLiveSlotsThanTheCapacity_ReturnsNull()
    {
        var first = SlotAt(FirstSlotPath, LaterDeadline);
        var read = ReadOf(CapacityKey, first);

        var until = read.HeldUntil();

        Assert.Null(until);
    }

    [Fact]
    public void HeldUntil_EverySlotLive_ReturnsTheEarliestDeadline()
    {
        var first = SlotAt(FirstSlotPath, LaterDeadline);
        var second = SlotAt(SecondSlotPath, EarlierDeadline);
        var read = ReadOf(CapacityKey, first, second);

        var until = read.HeldUntil();

        Assert.Equal(EarlierDeadline, until);
    }

    [Fact]
    public void HeldUntil_EverySlotHeldBySessions_ReturnsNoDeadline()
    {
        var first = HeldSlotAt(FirstSlotPath);
        var second = HeldSlotAt(SecondSlotPath);
        var read = ReadOf(CapacityKey, first, second);

        var until = read.HeldUntil();

        Assert.Equal(NoDeadline, until);
    }

    #endregion
}
