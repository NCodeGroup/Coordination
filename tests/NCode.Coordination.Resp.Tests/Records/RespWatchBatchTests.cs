// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using NCode.Coordination.Resp.Keys;
using NCode.Coordination.Resp.Server;
using StackExchange.Redis;

namespace NCode.Coordination.Resp.Records.Tests;

public sealed class RespWatchBatchTests
{
    private static Keyspace Keyspace { get; } = new("resp-tests", "batch");

    private static CoordinationKey CreateKey(string name) => Keyspace.CreateKey(name);

    private static RespWatchBatch CreateBatch(Func<CoordinationKey, bool>? matches = null) =>
        new(Keyspace, matches ?? (_ => true));

    private static RespChannelItem CreateTextItem(long revision, string text) =>
        RespChannelItem.ForMessage(revision, (RedisValue)text);

    private static RespChannelItem CreateItem(long revision, params string[] lines)
    {
        var number = revision.ToString(CultureInfo.InvariantCulture);
        string[] parts = [number, .. lines];
        var text = string.Join('\n', parts);

        return CreateTextItem(revision, text);
    }

    private static string Write(CoordinationKey key) => $"w{RespKeys.Name(key)}";

    private static string Delete(CoordinationKey key) => $"d{RespKeys.Name(key)}";

    private static StoredRecord CreateRecord(CoordinationKey key, long revision)
    {
        var value = "v"u8.ToArray();
        var stamp = new Revision(revision);
        return new StoredRecord(key, value, stamp);
    }

    #region Add Tests

    [Fact]
    public void Add_WhenAMessageWritesAndDeletesCoveredKeys_KeepsTheChangesInOrder()
    {
        var batch = CreateBatch();
        var a = CreateKey("a");
        var b = CreateKey("b");

        var writeA = Write(a);
        var deleteB = Delete(b);
        var writeB = Write(b);
        var first = CreateItem(5, writeA, deleteB);
        var second = CreateItem(6, writeB);
        var revision5 = new Revision(5);
        var revision6 = new Revision(6);
        RespWatchChange[] expected =
        [
            new RespWatchChange('w', a, revision5),
            new RespWatchChange('d', b, revision5),
            new RespWatchChange('w', b, revision6),
        ];

        batch.Add(first);
        batch.Add(second);

        Assert.Equal(2, batch.MessageCount);
        Assert.False(batch.InDoubt);
        Assert.Equal(expected, batch.Changes);
    }

    [Fact]
    public void Add_WhenAKeyIsNotCovered_SkipsIt()
    {
        var a = CreateKey("a");
        var b = CreateKey("b");
        var batch = CreateBatch(a.Equals);

        var writeA = Write(a);
        var writeB = Write(b);
        var deleteB = Delete(b);
        var item = CreateItem(5, writeA, writeB, deleteB);
        var revision = new Revision(5);
        var expected = new RespWatchChange('w', a, revision);

        batch.Add(item);

        Assert.Equal([expected], batch.Changes);
        Assert.Equal(1, batch.WrittenKeyCount);
        Assert.False(batch.InDoubt);
    }

    [Fact]
    public void Add_WhenALineIsAMembershipLine_SkipsIt()
    {
        var batch = CreateBatch();
        var a = CreateKey("a");

        var writeA = Write(a);
        var item = CreateItem(5, "mgroup", writeA);
        var revision = new Revision(5);
        var expected = new RespWatchChange('w', a, revision);

        batch.Add(item);

        Assert.Equal([expected], batch.Changes);
        Assert.False(batch.InDoubt);
    }

    [Fact]
    public void Add_WhenTheMessageIsMalformed_MarksTheBatchInDoubt()
    {
        var batch = CreateBatch();

        var item = CreateTextItem(5, "5\nw");

        batch.Add(item);

        Assert.True(batch.InDoubt);
        Assert.Equal(1, batch.MessageCount);
        Assert.Empty(batch.Changes);
    }

    [Fact]
    public void Add_WhenANameIsNotOneTheProviderWrote_MarksTheBatchInDoubtAndSkipsTheLine()
    {
        var batch = CreateBatch();
        var a = CreateKey("a");

        var write = Write(a);
        var item = CreateTextItem(5, $"5\nwx:ta\n{write}");
        var revision = new Revision(5);
        var expected = new RespWatchChange('w', a, revision);

        batch.Add(item);

        Assert.True(batch.InDoubt);
        Assert.Equal([expected], batch.Changes);
    }

    [Fact]
    public void Add_WhenTheItemIsAResync_ThrowsArgumentException()
    {
        var batch = CreateBatch();
        var item = RespChannelItem.ForResync(7);

        var exception = Assert.Throws<ArgumentException>(() => batch.Add(item));

        Assert.Equal("item", exception.ParamName);
    }

    #endregion

    #region WrittenKeyCount Property Tests

    [Fact]
    public void WrittenKeyCount_WhenAKeyIsWrittenTwice_CountsItOnce()
    {
        var batch = CreateBatch();
        var a = CreateKey("a");

        var write = Write(a);
        var first = CreateItem(5, write);
        var second = CreateItem(6, write);

        batch.Add(first);
        batch.Add(second);

        Assert.Equal(1, batch.WrittenKeyCount);
        Assert.Equal(2, batch.Changes.Count);
    }

    #endregion

    #region KeysToRead Tests

    [Fact]
    public void KeysToRead_WhenNothingIsHeld_ReturnsEachWrittenKeyOnceInFirstWriteOrder()
    {
        var batch = CreateBatch();
        var a = CreateKey("a");
        var b = CreateKey("b");
        var c = CreateKey("c");
        var writeA = Write(a);
        var writeB = Write(b);
        var writeC = Write(c);
        var first = CreateItem(5, writeB, writeA);
        var second = CreateItem(6, writeC, writeB);
        batch.Add(first);
        batch.Add(second);
        var held = new RespHeldRecords();

        var keys = batch.KeysToRead(held);

        Assert.Equal([b, a, c], keys);
    }

    [Fact]
    public void KeysToRead_WhenAKeyIsOnlyDeleted_LeavesItOut()
    {
        var batch = CreateBatch();
        var a = CreateKey("a");
        var b = CreateKey("b");
        var deleteA = Delete(a);
        var writeB = Write(b);
        var item = CreateItem(5, deleteA, writeB);
        batch.Add(item);
        var held = new RespHeldRecords();

        var keys = batch.KeysToRead(held);

        Assert.Equal([b], keys);
    }

    [Fact]
    public void KeysToRead_WhenTheHeldRecordIsAtTheLastWrite_LeavesTheKeyOut()
    {
        var batch = CreateBatch();
        var a = CreateKey("a");
        var b = CreateKey("b");
        var writeA = Write(a);
        var writeB = Write(b);
        var first = CreateItem(5, writeA, writeB);
        var second = CreateItem(6, writeA);
        batch.Add(first);
        batch.Add(second);
        var held = new RespHeldRecords();
        var record = CreateRecord(a, 6);
        held.Hold(record);

        var keys = batch.KeysToRead(held);

        Assert.Equal([b], keys);
    }

    [Fact]
    public void KeysToRead_WhenTheHeldRecordIsBelowTheLastWrite_ReadsTheKey()
    {
        var batch = CreateBatch();
        var a = CreateKey("a");
        var write = Write(a);
        var first = CreateItem(5, write);
        var second = CreateItem(6, write);
        batch.Add(first);
        batch.Add(second);
        var held = new RespHeldRecords();
        var record = CreateRecord(a, 5);
        held.Hold(record);

        var keys = batch.KeysToRead(held);

        Assert.Equal([a], keys);
    }

    #endregion
}
