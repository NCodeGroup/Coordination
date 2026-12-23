// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Records.Tests;

public sealed class ConsulRecordViewTests
{
    private const string UnreadableMessage =
        "A value under the provider's key prefix in Consul isn't one the provider wrote, so the operation stopped.";

    private const ulong FirstIndex = 7;

    private const ulong SecondIndex = 8;

    private const ulong ThirdIndex = 9;

    private const ulong ReadIndex = 10;

    private const long Now = 1_767_225_600_000;

    private const long Later = 1_767_225_660_000;

    private const ulong NoDeadline = 0;

    private const ulong EarlyDeadline = 1_767_225_630_000;

    private const ulong LateDeadline = 1_767_225_690_000;

    private const ulong PastDeadline = 1_767_225_599_000;

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static CoordinationKey FirstKey { get; } = Keyspace.CreateKey("cfg", "a");

    private static CoordinationKey SecondKey { get; } = Keyspace.CreateKey("cfg", "b");

    private static ConsulKeys Keys { get; } = new(ConsulTestScope.KeyPrefix);

    private static byte[] Data { get; } = [1, 2];

    private static byte[] OtherData { get; } = [3];

    private static Revision ReadRevision { get; } = new((long)ReadIndex);

    private static ConsulKvEntry EntryAt(CoordinationKey key, ulong index, ulong deadline)
    {
        var path = Keys.ForKey(key, ConsulKeys.Records);
        var value = ConsulStates.WriteRecord(key, Data);

        return new ConsulKvEntry
        {
            Key = path,
            Value = value,
            Flags = deadline,
            ModifyIndex = index,
        };
    }

    private static ConsulKvEntry EntryAt(CoordinationKey key, ulong index) =>
        EntryAt(key, index, NoDeadline);

    private static ConsulKvRead ReadOf(params ConsulKvEntry[] entries) =>
        new([.. entries], ReadIndex);

    private static void AssertUnreadable(CoordinationException exception)
    {
        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(UnreadableMessage, exception.Message);
    }

    private static ConsulRecordView ViewOf(params ConsulKvEntry[] entries)
    {
        var view = new ConsulRecordView(Keyspace);
        var found = ReadOf(entries);
        view.Resync(found, Now);

        return view;
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullKeyspace_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new ConsulRecordView(null!));

        Assert.Equal("keyspace", exception.ParamName);
    }

    #endregion

    #region Deadline Property Tests

    [Fact]
    public void Deadline_BeforeARead_IsZero()
    {
        var view = new ConsulRecordView(Keyspace);

        Assert.Equal(NoDeadline, view.Deadline);
    }

    #endregion

    #region Resync Tests

    [Fact]
    public void Resync_NullRead_Throws()
    {
        var view = new ConsulRecordView(Keyspace);

        var exception = Assert.Throws<ArgumentNullException>(() => view.Resync(null!, Now));

        Assert.Equal("found", exception.ParamName);
    }

    [Fact]
    public void Resync_Read_ReturnsAResyncAtTheReadsRevision()
    {
        var view = new ConsulRecordView(Keyspace);
        var entry = EntryAt(FirstKey, FirstIndex);
        var found = ReadOf(entry);

        var change = view.Resync(found, Now);

        Assert.True(change.IsResync);
        Assert.Equal(ReadRevision, change.Revision);
    }

    [Fact]
    public void Resync_RecordsWithDeadlines_TakesTheEarliestDeadline()
    {
        var late = EntryAt(FirstKey, FirstIndex, LateDeadline);
        var early = EntryAt(SecondKey, SecondIndex, EarlyDeadline);

        var view = ViewOf(late, early);

        Assert.Equal(EarlyDeadline, view.Deadline);
    }

    [Fact]
    public void Resync_RecordPastItsDeadline_LeavesItOut()
    {
        var past = EntryAt(FirstKey, FirstIndex, PastDeadline);
        var live = EntryAt(SecondKey, SecondIndex);
        var view = ViewOf(past, live);
        var found = ReadOf(live);

        var changes = view.Advance(found, Now);

        Assert.Empty(changes);
    }

    [Fact]
    public void Resync_RecordPastItsDeadline_TakesNoDeadlineFromIt()
    {
        var past = EntryAt(FirstKey, FirstIndex, PastDeadline);

        var view = ViewOf(past);

        Assert.Equal(NoDeadline, view.Deadline);
    }

    [Fact]
    public void Resync_KeyWithoutAPath_ThrowsUnavailableNotAppliedWithTheUnreadableMessage()
    {
        var view = new ConsulRecordView(Keyspace);
        var entry = new ConsulKvEntry { ModifyIndex = FirstIndex };
        var found = ReadOf(entry);

        var exception = Assert.Throws<CoordinationException>(() => view.Resync(found, Now));

        AssertUnreadable(exception);
    }

    [Fact]
    public void Resync_ValueTheProviderDidNotWrite_ThrowsUnavailableNotAppliedWithTheUnreadableMessage()
    {
        var view = new ConsulRecordView(Keyspace);
        var path = Keys.ForKey(FirstKey, ConsulKeys.Records);
        var entry = new ConsulKvEntry
        {
            Key = path,
            Value = OtherData,
            ModifyIndex = FirstIndex,
        };
        var found = ReadOf(entry);

        var exception = Assert.Throws<CoordinationException>(() => view.Resync(found, Now));

        AssertUnreadable(exception);
    }

    #endregion

    #region Advance Tests

    [Fact]
    public void Advance_NullRead_Throws()
    {
        var view = new ConsulRecordView(Keyspace);

        var exception = Assert.Throws<ArgumentNullException>(() => view.Advance(null!, Now));

        Assert.Equal("found", exception.ParamName);
    }

    [Fact]
    public void Advance_SameRecords_ReturnsNoChange()
    {
        var entry = EntryAt(FirstKey, FirstIndex);
        var view = ViewOf(entry);
        var found = ReadOf(entry);

        var changes = view.Advance(found, Now);

        Assert.Empty(changes);
    }

    [Fact]
    public void Advance_UnchangedRecord_DoesNotReadItsValueAgain()
    {
        var entry = EntryAt(FirstKey, FirstIndex);
        var view = ViewOf(entry);
        var unreadable = new ConsulKvEntry
        {
            Key = entry.Key,
            Value = OtherData,
            ModifyIndex = FirstIndex,
        };
        var found = ReadOf(unreadable);

        var changes = view.Advance(found, Now);

        Assert.Empty(changes);
    }

    [Fact]
    public void Advance_RecordWritten_ReturnsItAtItsRevision()
    {
        var view = ViewOf();
        var entry = EntryAt(FirstKey, FirstIndex);
        var found = ReadOf(entry);

        var changes = view.Advance(found, Now);

        var change = Assert.Single(changes);
        var value = change.Record?.Value.ToArray();
        Assert.Equal(RecordChangeKind.Written, change.Kind);
        Assert.Equal(FirstKey, change.Key);
        Assert.Equal(FirstIndex, (ulong)change.Revision.Value);
        Assert.Equal(Data, value);
    }

    [Fact]
    public void Advance_RecordChanged_ReturnsItAtItsNewRevision()
    {
        var before = EntryAt(FirstKey, FirstIndex);
        var view = ViewOf(before);
        var after = EntryAt(FirstKey, ThirdIndex);
        var found = ReadOf(after);

        var changes = view.Advance(found, Now);

        var change = Assert.Single(changes);
        Assert.Equal(RecordChangeKind.Written, change.Kind);
        Assert.Equal(ThirdIndex, (ulong)change.Revision.Value);
    }

    [Fact]
    public void Advance_TwoRecordsWritten_ReturnsThemInRevisionOrder()
    {
        var view = ViewOf();
        var later = EntryAt(SecondKey, ThirdIndex);
        var earlier = EntryAt(FirstKey, SecondIndex);
        var found = ReadOf(later, earlier);

        var changes = view.Advance(found, Now);

        Assert.Equal(2, changes.Length);
        Assert.Equal(FirstKey, changes[0].Key);
        Assert.Equal(SecondKey, changes[1].Key);
    }

    [Fact]
    public void Advance_TwoRecordsWrittenAtOneRevision_ReturnsAResyncAtTheReadsRevision()
    {
        var view = ViewOf();
        var first = EntryAt(FirstKey, SecondIndex);
        var second = EntryAt(SecondKey, SecondIndex);
        var found = ReadOf(first, second);

        var changes = view.Advance(found, Now);

        var change = Assert.Single(changes);
        Assert.True(change.IsResync);
        Assert.Equal(ReadRevision, change.Revision);
    }

    [Fact]
    public void Advance_RecordGone_ReturnsItsDeletionAtTheReadsRevision()
    {
        var entry = EntryAt(FirstKey, FirstIndex);
        var view = ViewOf(entry);
        var found = ReadOf();

        var changes = view.Advance(found, Now);

        var change = Assert.Single(changes);
        Assert.Equal(RecordChangeKind.Deleted, change.Kind);
        Assert.Equal(FirstKey, change.Key);
        Assert.Equal(ReadRevision, change.Revision);
    }

    [Fact]
    public void Advance_RecordGoneAfterAWrite_ReturnsTheWriteThenTheDeletion()
    {
        var gone = EntryAt(FirstKey, FirstIndex);
        var view = ViewOf(gone);
        var written = EntryAt(SecondKey, ThirdIndex);
        var found = ReadOf(written);

        var changes = view.Advance(found, Now);

        Assert.Equal(2, changes.Length);
        Assert.Equal(RecordChangeKind.Written, changes[0].Kind);
        Assert.Equal(SecondKey, changes[0].Key);
        Assert.Equal(RecordChangeKind.Deleted, changes[1].Kind);
        Assert.Equal(FirstKey, changes[1].Key);
    }

    [Fact]
    public void Advance_RecordGoneAtTheRevisionOfAWrite_ReturnsAResync()
    {
        var gone = EntryAt(FirstKey, FirstIndex);
        var view = ViewOf(gone);
        var written = EntryAt(SecondKey, ReadIndex);
        var found = ReadOf(written);

        var changes = view.Advance(found, Now);

        var change = Assert.Single(changes);
        Assert.True(change.IsResync);
    }

    [Fact]
    public void Advance_TwoRecordsGone_ReturnsAResyncAtTheReadsRevision()
    {
        var first = EntryAt(FirstKey, FirstIndex);
        var second = EntryAt(SecondKey, SecondIndex);
        var view = ViewOf(first, second);
        var found = ReadOf();

        var changes = view.Advance(found, Now);

        var change = Assert.Single(changes);
        Assert.True(change.IsResync);
        Assert.Equal(ReadRevision, change.Revision);
    }

    [Fact]
    public void Advance_RecordPastItsDeadline_ReturnsItsDeletion()
    {
        var expiring = EntryAt(FirstKey, FirstIndex, EarlyDeadline);
        var view = ViewOf(expiring);
        var found = ReadOf(expiring);

        var changes = view.Advance(found, Later);

        var change = Assert.Single(changes);
        Assert.Equal(RecordChangeKind.Deleted, change.Kind);
        Assert.Equal(FirstKey, change.Key);
    }

    [Fact]
    public void Advance_Read_TakesTheEarliestDeadlineOfItsLiveRecords()
    {
        var view = ViewOf();
        var late = EntryAt(FirstKey, FirstIndex, LateDeadline);
        var early = EntryAt(SecondKey, SecondIndex, EarlyDeadline);
        var found = ReadOf(late, early);

        view.Advance(found, Now);

        Assert.Equal(EarlyDeadline, view.Deadline);
    }

    [Fact]
    public void Advance_ChangedValueTheProviderDidNotWrite_ThrowsUnavailableNotAppliedWithTheUnreadableMessage()
    {
        var view = ViewOf();
        var path = Keys.ForKey(FirstKey, ConsulKeys.Records);
        var entry = new ConsulKvEntry
        {
            Key = path,
            Value = OtherData,
            ModifyIndex = FirstIndex,
        };
        var found = ReadOf(entry);

        var exception = Assert.Throws<CoordinationException>(() => view.Advance(found, Now));

        AssertUnreadable(exception);
    }

    #endregion
}
