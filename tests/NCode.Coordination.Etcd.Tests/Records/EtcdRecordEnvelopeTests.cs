// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Records.Tests;

public sealed class EtcdRecordEnvelopeTests
{
    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static Guid Uuid { get; } = new("0f8fad5b-d9cb-469f-a165-70867728950e");

    private static EtcdKeyValue KeyValue(byte[]? value, long modRevision = 9) =>
        new() { Value = value, ModRevision = modRevision };

    #region Write Tests

    [Fact]
    public void Write_Always_WritesTheVersionTheSegmentsAndTheValue()
    {
        var key = Keyspace.CreateKey("cfg", -2, Uuid);

        var bytes = EtcdRecordEnvelope.Write(key, (byte[])[1, 2]);

        var expected = Convert.FromHexString(
            "0103"
                + "740003636667"
                + "6EFFFFFFFFFFFFFFFE"
                + "750F8FAD5BD9CB469FA16570867728950E"
                + "0102"
        );
        Assert.Equal(expected, bytes);
    }

    [Fact]
    public void Write_SameSegmentsAndValue_GivesTheSameBytes()
    {
        var key = Keyspace.CreateKey("cfg", -2, Uuid);
        var deeper = key with { PartitionDepth = 1 };

        var first = EtcdRecordEnvelope.Write(key, (byte[])[1, 2]);
        var second = EtcdRecordEnvelope.Write(deeper, (byte[])[1, 2]);

        Assert.Equal(first, second);
    }

    [Fact]
    public void Write_NullKey_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            EtcdRecordEnvelope.Write(null!, (byte[])[1])
        );

        Assert.Equal("key", exception.ParamName);
    }

    #endregion

    #region Read Tests

    [Fact]
    public void Read_InTheKeyspace_GivesTheKeyTheValueAndTheRevision()
    {
        var longText = new string('é', KeySegment.MaxTextLength);
        var key = Keyspace.CreateKey("cfg", long.MinValue, Uuid, longText);
        byte[] value = [7, 8, 9];
        var envelope = EtcdRecordEnvelope.Write(key, value);
        var keyValue = KeyValue(envelope);

        var record = EtcdRecordEnvelope.Read(Keyspace, keyValue);
        var actualValue = record.Value.ToArray();

        Assert.Equal(key, record.Key);
        Assert.Equal(0, record.Key.PartitionDepth);
        Assert.Equal(value, actualValue);
        Assert.Equal(9, record.Revision.Value);
    }

    [Fact]
    public void Read_WithTheCallersKey_KeepsTheCallersKey()
    {
        var key = Keyspace.CreateKey("cfg", 5) with { PartitionDepth = 1 };
        var envelope = EtcdRecordEnvelope.Write(key, ReadOnlyMemory<byte>.Empty);
        var keyValue = KeyValue(envelope);

        var record = EtcdRecordEnvelope.Read(key, keyValue);

        Assert.Same(key, record.Key);
        Assert.Equal(1, record.Key.PartitionDepth);
        Assert.True(record.Value.IsEmpty);
        Assert.Equal(9, record.Revision.Value);
    }

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 1 })]
    [InlineData(new byte[] { 2, 1, (byte)'n', 0, 0, 0, 0, 0, 0, 0, 1 })]
    [InlineData(new byte[] { 1, 0 })]
    [InlineData(new byte[] { 1, 17 })]
    [InlineData(new byte[] { 1, 1 })]
    [InlineData(new byte[] { 1, 1, (byte)'x', 0, 1, (byte)'a' })]
    [InlineData(new byte[] { 1, 1, (byte)'t', 0, 0 })]
    [InlineData(new byte[] { 1, 1, (byte)'t', 0, 2, (byte)'a' })]
    [InlineData(new byte[] { 1, 1, (byte)'t', 0, 1, 0xFF })]
    [InlineData(new byte[] { 1, 1, (byte)'n', 0, 0, 0 })]
    [InlineData(new byte[] { 1, 1, (byte)'u', 0, 0, 0 })]
    public void Read_NotAnEnvelope_ThrowsFormatException(byte[] bytes)
    {
        var keyValue = KeyValue(bytes);
        var exception = Assert.Throws<FormatException>(() =>
            EtcdRecordEnvelope.Read(Keyspace, keyValue)
        );

        Assert.Equal(EtcdRecordEnvelope.UnreadableMessage, exception.Message);
    }

    [Fact]
    public void Read_ValueLongerThanARecordHolds_ThrowsFormatException()
    {
        var key = Keyspace.CreateKey("cfg");
        var tooLong = new byte[CoordinationLimits.MaxValueLength + 1];
        var envelope = EtcdRecordEnvelope.Write(key, tooLong);
        var keyValue = KeyValue(envelope);

        var exception = Assert.Throws<FormatException>(() =>
            EtcdRecordEnvelope.Read(Keyspace, keyValue)
        );

        Assert.Equal(EtcdRecordEnvelope.UnreadableMessage, exception.Message);
    }

    [Fact]
    public void Read_NoModRevision_ThrowsFormatException()
    {
        var key = Keyspace.CreateKey("cfg");
        var envelope = EtcdRecordEnvelope.Write(key, (byte[])[1]);
        var keyValue = KeyValue(envelope, modRevision: 0);

        var exception = Assert.Throws<FormatException>(() =>
            EtcdRecordEnvelope.Read(Keyspace, keyValue)
        );

        Assert.Equal(EtcdRecordEnvelope.UnreadableMessage, exception.Message);
    }

    [Fact]
    public void Read_NoModRevisionWithTheCallersKey_ThrowsFormatException()
    {
        var key = Keyspace.CreateKey("cfg");
        var envelope = EtcdRecordEnvelope.Write(key, (byte[])[1]);
        var keyValue = KeyValue(envelope, modRevision: 0);

        var exception = Assert.Throws<FormatException>(() =>
            EtcdRecordEnvelope.Read(key, keyValue)
        );

        Assert.Equal(EtcdRecordEnvelope.UnreadableMessage, exception.Message);
        Assert.IsType<ArgumentOutOfRangeException>(exception.InnerException);
    }

    [Fact]
    public void Read_NullKeyspace_Throws()
    {
        Keyspace keyspace = null!;
        var keyValue = KeyValue(null);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            EtcdRecordEnvelope.Read(keyspace, keyValue)
        );

        Assert.Equal("keyspace", exception.ParamName);
    }

    [Fact]
    public void Read_NullKeyValueInTheKeyspace_Throws()
    {
        EtcdKeyValue keyValue = null!;

        var exception = Assert.Throws<ArgumentNullException>(() =>
            EtcdRecordEnvelope.Read(Keyspace, keyValue)
        );

        Assert.Equal("keyValue", exception.ParamName);
    }

    [Fact]
    public void Read_NullCallersKey_Throws()
    {
        CoordinationKey key = null!;
        var keyValue = KeyValue(null);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            EtcdRecordEnvelope.Read(key, keyValue)
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public void Read_NullKeyValueWithTheCallersKey_Throws()
    {
        var key = Keyspace.CreateKey("cfg");
        EtcdKeyValue keyValue = null!;

        var exception = Assert.Throws<ArgumentNullException>(() =>
            EtcdRecordEnvelope.Read(key, keyValue)
        );

        Assert.Equal("keyValue", exception.ParamName);
    }

    #endregion
}
