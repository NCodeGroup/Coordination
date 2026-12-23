// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Records.Tests;

public sealed class ConsulRecordsTests
{
    private const string PrefixSegment = "cfg";

    private const ulong RecordIndex = 7;

    private const long Now = 1_767_225_600_000;

    private const ulong LiveDeadline = 1_767_225_660_000;

    private const ulong PastDeadline = 1_767_225_599_000;

    private const ulong ReadIndex = 50;

    private const int Limit = 10;

    private const string UnreadableMessage =
        "A value under the provider's key prefix in Consul isn't one the provider wrote, so the operation stopped.";

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static Revision RecordRevision { get; } = new((long)RecordIndex);

    private static Revision ReadRevision { get; } = new((long)ReadIndex);

    private static Revision LowestRevision { get; } = new(1);

    private static CoordinationKey Key { get; } = Keyspace.CreateKey(PrefixSegment);

    private static CoordinationKey FirstKey { get; } = Keyspace.CreateKey(PrefixSegment, "a");

    private static CoordinationKey SecondKey { get; } = Keyspace.CreateKey(PrefixSegment, "b");

    private static CoordinationKey ThirdKey { get; } = Keyspace.CreateKey(PrefixSegment, "c");

    private static ConsulKeys Keys { get; } = new(ConsulTestScope.KeyPrefix);

    private static byte[] Data { get; } = [1, 2];

    private static ConsulKvEntry EntryAt(CoordinationKey key, ulong index)
    {
        var path = Keys.ForKey(key, ConsulKeys.Records);
        var value = ConsulStates.WriteRecord(key, Data);

        return new ConsulKvEntry
        {
            Key = path,
            Value = value,
            Flags = LiveDeadline,
            ModifyIndex = index,
        };
    }

    private static ConsulKvEntry ExpiredEntry(CoordinationKey key)
    {
        var path = Keys.ForKey(key, ConsulKeys.Records);
        var value = ConsulStates.WriteRecord(key, Data);

        return new ConsulKvEntry
        {
            Key = path,
            Value = value,
            Flags = PastDeadline,
            ModifyIndex = RecordIndex,
        };
    }

    private static ConsulKvEntry[] ThreeEntries()
    {
        var first = EntryAt(FirstKey, RecordIndex);
        var second = EntryAt(SecondKey, RecordIndex);
        var third = EntryAt(ThirdKey, RecordIndex);

        return [first, second, third];
    }

    private static string[] DigestsInOrder(ConsulKvEntry[] entries)
    {
        var digests = new string[entries.Length];
        for (var position = 0; position < digests.Length; position++)
        {
            var path = entries[position].Key ?? string.Empty;
            digests[position] = ConsulKeys.Digest(path);
        }

        Array.Sort(digests, StringComparer.Ordinal);

        return digests;
    }

    private static string[] DigestsOf(RecordPage page)
    {
        var digests = new string[page.Records.Length];
        for (var position = 0; position < digests.Length; position++)
        {
            var path = Keys.ForKey(page.Records[position].Key, ConsulKeys.Records);
            digests[position] = ConsulKeys.Digest(path);
        }

        return digests;
    }

    private static ConsulKvRead Found(ConsulKvEntry[] entries, ulong index)
    {
        var immutable = ImmutableArray.Create(entries);

        return new ConsulKvRead(immutable, index);
    }

    private static ConsulRecordListing Listing(int limit, string? after) =>
        new()
        {
            Keyspace = Keyspace,
            Now = Now,
            Limit = limit,
            After = after,
        };

    #region RevisionOf Tests

    [Fact]
    public void RevisionOf_Index_IsTheIndex()
    {
        var revision = ConsulRecords.RevisionOf(RecordIndex);

        Assert.Equal(RecordRevision, revision);
    }

    [Fact]
    public void RevisionOf_Zero_IsOne()
    {
        var revision = ConsulRecords.RevisionOf(0);

        Assert.Equal(LowestRevision, revision);
    }

    [Fact]
    public void RevisionOf_IndexPastTheLargestLong_IsTheLargestLong()
    {
        var expected = new Revision(long.MaxValue);

        var revision = ConsulRecords.RevisionOf(ulong.MaxValue);

        Assert.Equal(expected, revision);
    }

    [Fact]
    public void RevisionOf_ReadAboveItsKeys_IsTheReadsIndex()
    {
        var entry = EntryAt(FirstKey, RecordIndex);
        var found = new ConsulKvRead([entry], ReadIndex);

        var revision = ConsulRecords.RevisionOf(found);

        Assert.Equal(ReadRevision, revision);
    }

    [Fact]
    public void RevisionOf_ReadBelowAKey_IsTheKeysIndex()
    {
        var entry = EntryAt(FirstKey, ReadIndex);
        var found = new ConsulKvRead([entry], RecordIndex);

        var revision = ConsulRecords.RevisionOf(found);

        Assert.Equal(ReadRevision, revision);
    }

    [Fact]
    public void RevisionOf_ReadWithNoIndexAndNoKey_IsOne()
    {
        var found = new ConsulKvRead([], 0);

        var revision = ConsulRecords.RevisionOf(found);

        Assert.Equal(LowestRevision, revision);
    }

    [Fact]
    public void RevisionOf_NullRead_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => ConsulRecords.RevisionOf(null!));

        Assert.Equal("found", exception.ParamName);
    }

    #endregion

    #region WrittenAt Tests

    [Fact]
    public void WrittenAt_Index_IsWrittenAtItsRevision()
    {
        var expected = new Revision(9);

        var result = ConsulRecords.WrittenAt(9);

        Assert.True(result.IsWritten);
        Assert.Equal(expected, result.Revision);
    }

    [Fact]
    public void WrittenAt_Zero_ThrowsUnavailableOutcomeUnknownWithTheNoIndexMessage()
    {
        const string expected =
            "Consul applied the write but named no index for it, so the record's revision is unknown.";

        var exception = Assert.Throws<CoordinationException>(() => ConsulRecords.WrittenAt(0));

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
        Assert.Equal(expected, exception.Message);
    }

    #endregion

    #region RecordOf Tests

    [Fact]
    public void RecordOf_NullStored_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulRecords.RecordOf(Keyspace, null!)
        );

        Assert.Equal("stored", exception.ParamName);
    }

    [Fact]
    public void RecordOf_StoredRecord_ReadsItsKey()
    {
        var stored = EntryAt(FirstKey, RecordIndex);

        var record = ConsulRecords.RecordOf(Keyspace, stored);

        Assert.Equal(FirstKey, record.Key);
    }

    [Fact]
    public void RecordOf_StoredRecord_ReadsItsValue()
    {
        var stored = EntryAt(FirstKey, RecordIndex);

        var record = ConsulRecords.RecordOf(Keyspace, stored);

        var value = record.Value.ToArray();
        Assert.Equal(Data, value);
    }

    [Fact]
    public void RecordOf_StoredRecord_HasItsModifyIndexAsItsRevision()
    {
        var stored = EntryAt(FirstKey, RecordIndex);

        var record = ConsulRecords.RecordOf(Keyspace, stored);

        Assert.Equal(RecordRevision, record.Revision);
    }

    #endregion

    #region IsToken Tests

    [Fact]
    public void IsToken_DigestOfAPath_IsTrue()
    {
        var path = Keys.ForKey(Key, ConsulKeys.Records);
        var digest = ConsulKeys.Digest(path);

        var result = ConsulRecords.IsToken(digest);

        Assert.True(result);
    }

    [Fact]
    public void IsToken_ShorterText_IsFalse()
    {
        var text = new string('A', ConsulRecords.TokenLength - 1);

        var result = ConsulRecords.IsToken(text);

        Assert.False(result);
    }

    [Fact]
    public void IsToken_TextOutsideTheAlphabet_IsFalse()
    {
        var text = new string('!', ConsulRecords.TokenLength);

        var result = ConsulRecords.IsToken(text);

        Assert.False(result);
    }

    [Fact]
    public void IsToken_NullToken_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => ConsulRecords.IsToken(null!));

        Assert.Equal("token", exception.ParamName);
    }

    #endregion

    #region PageOf Tests

    [Fact]
    public void PageOf_NullFound_Throws()
    {
        var listing = Listing(Limit, null);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulRecords.PageOf(null!, listing)
        );

        Assert.Equal("found", exception.ParamName);
    }

    [Fact]
    public void PageOf_NullListing_Throws()
    {
        var found = Found([], ReadIndex);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulRecords.PageOf(found, null!)
        );

        Assert.Equal("listing", exception.ParamName);
    }

    [Fact]
    public void PageOf_RecordPastItsDeadline_LeavesItOut()
    {
        var live = EntryAt(FirstKey, RecordIndex);
        var expired = ExpiredEntry(SecondKey);
        var found = Found([live, expired], ReadIndex);
        var listing = Listing(Limit, null);

        var page = ConsulRecords.PageOf(found, listing);

        var only = Assert.Single(page.Records);
        Assert.Equal(FirstKey, only.Key);
    }

    [Fact]
    public void PageOf_EntryWithoutAPath_ThrowsUnavailableNotAppliedWithTheUnreadableMessage()
    {
        var value = ConsulStates.WriteRecord(FirstKey, Data);
        var unnamed = new ConsulKvEntry
        {
            Value = value,
            Flags = LiveDeadline,
            ModifyIndex = RecordIndex,
        };
        var found = Found([unnamed], ReadIndex);
        var listing = Listing(Limit, null);

        var exception = Assert.Throws<CoordinationException>(() =>
            ConsulRecords.PageOf(found, listing)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(UnreadableMessage, exception.Message);
    }

    [Fact]
    public void PageOf_RecordsPastTheLimit_ListsThoseOfTheLeastDigests()
    {
        var entries = ThreeEntries();
        var digests = DigestsInOrder(entries);
        string[] expected = [digests[0], digests[1]];
        var found = Found(entries, ReadIndex);
        var listing = Listing(2, null);

        var page = ConsulRecords.PageOf(found, listing);

        var listed = DigestsOf(page);
        Assert.Equal(expected, listed);
    }

    [Fact]
    public void PageOf_RecordsPastTheLimit_GivesTheDigestOfTheLastListedPathAsTheToken()
    {
        var entries = ThreeEntries();
        var digests = DigestsInOrder(entries);
        var found = Found(entries, ReadIndex);
        var listing = Listing(2, null);

        var page = ConsulRecords.PageOf(found, listing);

        Assert.Equal(digests[1], page.ContinuationToken);
    }

    [Fact]
    public void PageOf_RecordsWithinTheLimit_GivesNoToken()
    {
        var entries = ThreeEntries();
        var found = Found(entries, ReadIndex);
        var listing = Listing(3, null);

        var page = ConsulRecords.PageOf(found, listing);

        Assert.Null(page.ContinuationToken);
    }

    [Fact]
    public void PageOf_Token_ListsTheRecordsWhoseDigestsFollowIt()
    {
        var entries = ThreeEntries();
        var digests = DigestsInOrder(entries);
        string[] expected = [digests[1], digests[2]];
        var found = Found(entries, ReadIndex);
        var listing = Listing(Limit, digests[0]);

        var page = ConsulRecords.PageOf(found, listing);

        var listed = DigestsOf(page);
        Assert.Equal(expected, listed);
    }

    [Fact]
    public void PageOf_IndexAboveEveryRecord_IsThePagesRevision()
    {
        var entries = ThreeEntries();
        var found = Found(entries, ReadIndex);
        var listing = Listing(Limit, null);

        var page = ConsulRecords.PageOf(found, listing);

        Assert.Equal(ReadRevision, page.Revision);
    }

    [Fact]
    public void PageOf_IndexBelowARecord_HasThatRecordsRevision()
    {
        var entries = ThreeEntries();
        var found = Found(entries, 3);
        var listing = Listing(Limit, null);

        var page = ConsulRecords.PageOf(found, listing);

        Assert.Equal(RecordRevision, page.Revision);
    }

    [Fact]
    public void PageOf_NoIndexAndNoRecord_HasRevisionOne()
    {
        var found = Found([], 0);
        var listing = Listing(Limit, null);

        var page = ConsulRecords.PageOf(found, listing);

        Assert.Equal(LowestRevision, page.Revision);
    }

    #endregion
}
