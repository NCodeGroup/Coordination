// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Resp.Records.Tests;

public sealed class RespHeldRecordsTests
{
    private static Keyspace Keyspace { get; } = new("resp-tests", "held");

    private static CoordinationKey CreateKey(string name) => Keyspace.CreateKey(name);

    private static StoredRecord CreateRecord(CoordinationKey key, long revision)
    {
        var value = "v"u8.ToArray();
        var stamp = new Revision(revision);
        return new StoredRecord(key, value, stamp);
    }

    #region TryTake Tests

    [Fact]
    public void TryTake_WhenNothingIsHeld_ReturnsFalse()
    {
        var held = new RespHeldRecords();
        var key = CreateKey("a");
        var revision = new Revision(5);

        var taken = held.TryTake(key, revision, out var record);

        Assert.False(taken);
        Assert.Null(record);
    }

    [Fact]
    public void TryTake_WhenHeldAtTheRevision_ReturnsTheRecordOnce()
    {
        var held = new RespHeldRecords();
        var key = CreateKey("a");
        var stored = CreateRecord(key, 5);
        held.Hold(stored);
        var revision = new Revision(5);

        var first = held.TryTake(key, revision, out var record);
        var second = held.TryTake(key, revision, out var again);

        Assert.True(first);
        Assert.Same(stored, record);
        Assert.False(second);
        Assert.Null(again);
    }

    [Fact]
    public void TryTake_WhenHeldAboveTheRevision_ReturnsTrueWithoutARecordAndKeepsIt()
    {
        var held = new RespHeldRecords();
        var key = CreateKey("a");
        var stored = CreateRecord(key, 7);
        held.Hold(stored);
        var earlier = new Revision(5);
        var later = new Revision(7);

        var skipped = held.TryTake(key, earlier, out var record);
        var taken = held.TryTake(key, later, out var kept);

        Assert.True(skipped);
        Assert.Null(record);
        Assert.True(taken);
        Assert.Same(stored, kept);
    }

    [Fact]
    public void TryTake_WhenHeldBelowTheRevision_ReturnsFalseAndDropsIt()
    {
        var held = new RespHeldRecords();
        var key = CreateKey("a");
        var stored = CreateRecord(key, 3);
        held.Hold(stored);
        var revision = new Revision(5);
        var heldRevision = new Revision(3);

        var first = held.TryTake(key, revision, out var record);
        var second = held.TryTake(key, heldRevision, out var again);

        Assert.False(first);
        Assert.Null(record);
        Assert.False(second);
        Assert.Null(again);
    }

    #endregion

    #region Covers Tests

    [Fact]
    public void Covers_WhenNothingIsHeld_ReturnsFalse()
    {
        var held = new RespHeldRecords();
        var key = CreateKey("a");
        var revision = new Revision(5);

        var covers = held.Covers(key, revision);

        Assert.False(covers);
    }

    [Fact]
    public void Covers_WhenHeldAtTheRevision_ReturnsTrue()
    {
        var held = new RespHeldRecords();
        var key = CreateKey("a");
        var stored = CreateRecord(key, 5);
        held.Hold(stored);
        var revision = new Revision(5);

        var covers = held.Covers(key, revision);

        Assert.True(covers);
    }

    [Fact]
    public void Covers_WhenHeldAboveTheRevision_ReturnsTrue()
    {
        var held = new RespHeldRecords();
        var key = CreateKey("a");
        var stored = CreateRecord(key, 7);
        held.Hold(stored);
        var revision = new Revision(5);

        var covers = held.Covers(key, revision);

        Assert.True(covers);
    }

    [Fact]
    public void Covers_WhenHeldBelowTheRevision_ReturnsFalse()
    {
        var held = new RespHeldRecords();
        var key = CreateKey("a");
        var stored = CreateRecord(key, 5);
        held.Hold(stored);
        var revision = new Revision(7);

        var covers = held.Covers(key, revision);

        Assert.False(covers);
    }

    [Fact]
    public void Covers_WhenAnotherKeyIsHeld_ReturnsFalse()
    {
        var held = new RespHeldRecords();
        var heldKey = CreateKey("a");
        var askedKey = CreateKey("b");
        var stored = CreateRecord(heldKey, 7);
        held.Hold(stored);
        var revision = new Revision(5);

        var covers = held.Covers(askedKey, revision);

        Assert.False(covers);
    }

    #endregion

    #region Hold Tests

    [Fact]
    public void Hold_WhenTheKeyIsHeld_ReplacesIt()
    {
        var held = new RespHeldRecords();
        var key = CreateKey("a");
        var first = CreateRecord(key, 5);
        var second = CreateRecord(key, 6);
        held.Hold(first);
        held.Hold(second);
        var revision = new Revision(6);

        var taken = held.TryTake(key, revision, out var record);

        Assert.True(taken);
        Assert.Same(second, record);
    }

    #endregion

    #region Drop Tests

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    public void Drop_WhenHeldAtOrBelowTheRevision_RemovesIt(long dropped)
    {
        var held = new RespHeldRecords();
        var key = CreateKey("a");
        var stored = CreateRecord(key, 5);
        held.Hold(stored);
        var deleted = new Revision(dropped);
        var heldRevision = new Revision(5);

        held.Drop(key, deleted);
        var taken = held.TryTake(key, heldRevision, out var record);

        Assert.False(taken);
        Assert.Null(record);
    }

    [Fact]
    public void Drop_WhenHeldAboveTheRevision_KeepsIt()
    {
        var held = new RespHeldRecords();
        var key = CreateKey("a");
        var stored = CreateRecord(key, 5);
        held.Hold(stored);
        var deleted = new Revision(4);
        var heldRevision = new Revision(5);

        held.Drop(key, deleted);
        var taken = held.TryTake(key, heldRevision, out var record);

        Assert.True(taken);
        Assert.Same(stored, record);
    }

    #endregion

    #region Clear Tests

    [Fact]
    public void Clear_WhenRecordsAreHeld_RemovesEveryOne()
    {
        var held = new RespHeldRecords();
        var firstKey = CreateKey("a");
        var secondKey = CreateKey("b");
        var first = CreateRecord(firstKey, 5);
        var second = CreateRecord(secondKey, 6);
        held.Hold(first);
        held.Hold(second);
        var firstRevision = new Revision(5);
        var secondRevision = new Revision(6);

        held.Clear();
        var firstTaken = held.TryTake(firstKey, firstRevision, out var firstRecord);
        var secondTaken = held.TryTake(secondKey, secondRevision, out var secondRecord);

        Assert.False(firstTaken);
        Assert.Null(firstRecord);
        Assert.False(secondTaken);
        Assert.Null(secondRecord);
    }

    #endregion
}
