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

    private static RespChannelItem CreateItem(long revision, params string[] lines) =>
        CreateTextItem(
            revision,
            string.Join('\n', [revision.ToString(CultureInfo.InvariantCulture), .. lines])
        );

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

        batch.Add(CreateItem(5, Write(a), Delete(b)));
        batch.Add(CreateItem(6, Write(b)));

        Assert.Equal(2, batch.MessageCount);
        Assert.False(batch.InDoubt);
        Assert.Equal(
            [
                new RespWatchChange('w', a, new Revision(5)),
                new RespWatchChange('d', b, new Revision(5)),
                new RespWatchChange('w', b, new Revision(6)),
            ],
            batch.Changes
        );
    }

    [Fact]
    public void Add_WhenAKeyIsNotCovered_SkipsIt()
    {
        var a = CreateKey("a");
        var b = CreateKey("b");
        var batch = CreateBatch(a.Equals);

        batch.Add(CreateItem(5, Write(a), Write(b), Delete(b)));

        Assert.Equal([new RespWatchChange('w', a, new Revision(5))], batch.Changes);
        Assert.Equal(1, batch.WrittenKeyCount);
        Assert.False(batch.InDoubt);
    }

    [Fact]
    public void Add_WhenALineIsAMembershipLine_SkipsIt()
    {
        var batch = CreateBatch();
        var a = CreateKey("a");

        batch.Add(CreateItem(5, "mgroup", Write(a)));

        Assert.Equal([new RespWatchChange('w', a, new Revision(5))], batch.Changes);
        Assert.False(batch.InDoubt);
    }

    [Fact]
    public void Add_WhenTheMessageIsMalformed_MarksTheBatchInDoubt()
    {
        var batch = CreateBatch();

        batch.Add(CreateTextItem(5, "5\nw"));

        Assert.True(batch.InDoubt);
        Assert.Equal(1, batch.MessageCount);
        Assert.Empty(batch.Changes);
    }

    [Fact]
    public void Add_WhenANameIsNotOneTheProviderWrote_MarksTheBatchInDoubtAndSkipsTheLine()
    {
        var batch = CreateBatch();
        var a = CreateKey("a");

        batch.Add(CreateTextItem(5, $"5\nwx:ta\n{Write(a)}"));

        Assert.True(batch.InDoubt);
        Assert.Equal([new RespWatchChange('w', a, new Revision(5))], batch.Changes);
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

    #region WrittenKeyCount Tests

    [Fact]
    public void WrittenKeyCount_WhenAKeyIsWrittenTwice_CountsItOnce()
    {
        var batch = CreateBatch();
        var a = CreateKey("a");

        batch.Add(CreateItem(5, Write(a)));
        batch.Add(CreateItem(6, Write(a)));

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
        batch.Add(CreateItem(5, Write(b), Write(a)));
        batch.Add(CreateItem(6, Write(c), Write(b)));

        var keys = batch.KeysToRead(new RespHeldRecords());

        Assert.Equal([b, a, c], keys);
    }

    [Fact]
    public void KeysToRead_WhenAKeyIsOnlyDeleted_LeavesItOut()
    {
        var batch = CreateBatch();
        var a = CreateKey("a");
        var b = CreateKey("b");
        batch.Add(CreateItem(5, Delete(a), Write(b)));

        var keys = batch.KeysToRead(new RespHeldRecords());

        Assert.Equal([b], keys);
    }

    [Fact]
    public void KeysToRead_WhenTheHeldRecordIsAtTheLastWrite_LeavesTheKeyOut()
    {
        var batch = CreateBatch();
        var a = CreateKey("a");
        var b = CreateKey("b");
        batch.Add(CreateItem(5, Write(a), Write(b)));
        batch.Add(CreateItem(6, Write(a)));
        var held = new RespHeldRecords();
        held.Hold(CreateRecord(a, 6));

        var keys = batch.KeysToRead(held);

        Assert.Equal([b], keys);
    }

    [Fact]
    public void KeysToRead_WhenTheHeldRecordIsBelowTheLastWrite_ReadsTheKey()
    {
        var batch = CreateBatch();
        var a = CreateKey("a");
        batch.Add(CreateItem(5, Write(a)));
        batch.Add(CreateItem(6, Write(a)));
        var held = new RespHeldRecords();
        held.Hold(CreateRecord(a, 5));

        var keys = batch.KeysToRead(held);

        Assert.Equal([a], keys);
    }

    #endregion
}
