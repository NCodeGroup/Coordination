// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Values.Tests;

public sealed class ConsulStatesTests
{
    private const string UnreadableMessage =
        "A value under the provider's key prefix in Consul isn't one the provider wrote, so the operation stopped.";

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static CoordinationKey Key { get; } = Keyspace.CreateKey("a", 2L);

    private static CoordinationKey SetKey { get; } = Keyspace.CreateKey("set");

    private static CoordinationKey PartitionedKey { get; } = Key with { PartitionDepth = 1 };

    private static Guid MemberId { get; } = new("0f8fad5b-d9cb-469f-a165-70867728950e");

    private static byte[] Data { get; } = [1, 2];

    public static TheoryData<KeySegment> Members { get; } =
    [KeySegment.FromString("m1"), KeySegment.FromInt64(-5), KeySegment.FromGuid(MemberId)];

    private static byte[]? BytesOf(string? text) =>
        text is null ? null : Encoding.UTF8.GetBytes(text);

    private static void AssertUnreadable(CoordinationException exception)
    {
        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(UnreadableMessage, exception.Message);
    }

    #region WriteKey Tests

    [Fact]
    public void WriteKey_Key_WritesItsSegments()
    {
        const string expected = """{"v":1,"key":[{"t":"a"},{"n":2}],"count":0}""";

        var value = ConsulStates.WriteKey(Key);

        var text = Encoding.UTF8.GetString(value);
        Assert.Equal(expected, text);
    }

    [Fact]
    public void WriteKey_NullKey_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => ConsulStates.WriteKey(null!));

        Assert.Equal("key", exception.ParamName);
    }

    #endregion

    #region WriteCount Tests

    [Fact]
    public void WriteCount_KeyAndCount_WritesTheCount()
    {
        const string expected = """{"v":1,"key":[{"t":"a"},{"n":2}],"count":3}""";

        var value = ConsulStates.WriteCount(Key, 3);

        var text = Encoding.UTF8.GetString(value);
        Assert.Equal(expected, text);
    }

    [Fact]
    public void WriteCount_NullKey_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulStates.WriteCount(null!, 3)
        );

        Assert.Equal("key", exception.ParamName);
    }

    #endregion

    #region WriteMember Tests

    [Fact]
    public void WriteMember_KeyAndMember_WritesTheMember()
    {
        const string expected = """{"v":1,"key":[{"t":"set"}],"count":0,"member":{"t":"m1"}}""";
        var member = KeySegment.FromString("m1");

        var value = ConsulStates.WriteMember(SetKey, member);

        var text = Encoding.UTF8.GetString(value);
        Assert.Equal(expected, text);
    }

    [Fact]
    public void WriteMember_NullKey_Throws()
    {
        var member = KeySegment.FromString("m1");

        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulStates.WriteMember(null!, member)
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public void WriteMember_NullMember_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulStates.WriteMember(SetKey, null!)
        );

        Assert.Equal("member", exception.ParamName);
    }

    #endregion

    #region WriteRecord Tests

    [Fact]
    public void WriteRecord_KeyOfDepthZero_WritesNoDepth()
    {
        const string expected = """{"v":1,"key":[{"t":"a"},{"n":2}],"count":0,"record":"AQI="}""";

        var value = ConsulStates.WriteRecord(Key, Data);

        var text = Encoding.UTF8.GetString(value);
        Assert.Equal(expected, text);
    }

    [Fact]
    public void WriteRecord_KeyWithAPartitionDepth_WritesTheDepth()
    {
        const string expected =
            """{"v":1,"key":[{"t":"a"},{"n":2}],"count":0,"depth":1,"record":"AQI="}""";

        var value = ConsulStates.WriteRecord(PartitionedKey, Data);

        var text = Encoding.UTF8.GetString(value);
        Assert.Equal(expected, text);
    }

    [Fact]
    public void WriteRecord_NullKey_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulStates.WriteRecord(null!, Data)
        );

        Assert.Equal("key", exception.ParamName);
    }

    #endregion

    #region WithCount Tests

    [Fact]
    public void WithCount_ReadState_WritesTheCountUnderTheSameKey()
    {
        var written = ConsulStates.WriteCount(Key, 3);
        var state = ConsulStates.Read(written);

        var value = ConsulStates.WithCount(state, 2);

        var expected = ConsulStates.WriteCount(Key, 2);
        Assert.Equal(expected, value);
    }

    [Fact]
    public void WithCount_NullState_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulStates.WithCount(null!, 2)
        );

        Assert.Equal("state", exception.ParamName);
    }

    #endregion

    #region Read Tests

    [Fact]
    public void Read_WrittenCount_ReadsTheCount()
    {
        var value = ConsulStates.WriteCount(Key, long.MaxValue);

        var state = ConsulStates.Read(value);

        Assert.Equal(long.MaxValue, state.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{"v":2,"count":1}""")]
    [InlineData("""{"v":1,"key":[]}""")]
    [InlineData("""{"v":1,"count":0}""")]
    [InlineData("""{"v":1,"key":null,"count":0}""")]
    [InlineData("null")]
    public void Read_ValueTheProviderDidNotWrite_ThrowsUnavailableNotAppliedWithTheUnreadableMessage(
        string? text
    )
    {
        var value = BytesOf(text);

        var exception = Assert.Throws<CoordinationException>(() => ConsulStates.Read(value));

        AssertUnreadable(exception);
    }

    #endregion

    #region CountOf Tests

    [Fact]
    public void CountOf_AbsentKey_ReturnsZero()
    {
        var count = ConsulStates.CountOf(null);

        Assert.Equal(0, count);
    }

    [Fact]
    public void CountOf_KeyThatHoldsACount_ReturnsTheCount()
    {
        var value = ConsulStates.WriteCount(Key, 5);
        var stored = new ConsulKvEntry { Value = value };

        var count = ConsulStates.CountOf(stored);

        Assert.Equal(5, count);
    }

    #endregion

    #region ReadMember Tests

    [Theory]
    [MemberData(nameof(Members))]
    public void ReadMember_WrittenMember_ReadsTheMember(KeySegment member)
    {
        var value = ConsulStates.WriteMember(SetKey, member);

        var read = ConsulStates.ReadMember(value);

        Assert.Equal(member, read);
    }

    [Theory]
    [InlineData("""{"v":1,"key":[{"t":"set"}],"count":0}""")]
    [InlineData("""{"v":1,"key":[{"t":"set"}],"count":0,"member":{}}""")]
    [InlineData("""{"v":1,"key":[{"t":"set"}],"count":0,"member":{"t":"a","n":1}}""")]
    [InlineData("""{"v":1,"key":[{"t":"set"}],"count":0,"member":{"t":""}}""")]
    public void ReadMember_ValueWithoutOneValidMember_ThrowsUnavailableNotAppliedWithTheUnreadableMessage(
        string text
    )
    {
        var value = BytesOf(text);

        var exception = Assert.Throws<CoordinationException>(() => ConsulStates.ReadMember(value));

        AssertUnreadable(exception);
    }

    #endregion

    #region ReadRecord Tests

    [Fact]
    public void ReadRecord_WrittenRecord_ReadsItsKeyWithItsDepth()
    {
        var value = ConsulStates.WriteRecord(PartitionedKey, Data);

        var (key, _) = ConsulStates.ReadRecord(Keyspace, value);

        Assert.Equal(PartitionedKey, key);
    }

    [Fact]
    public void ReadRecord_WrittenRecord_ReadsItsBytes()
    {
        var value = ConsulStates.WriteRecord(Key, Data);

        var (_, data) = ConsulStates.ReadRecord(Keyspace, value);

        Assert.Equal(Data, data);
    }

    [Fact]
    public void ReadRecord_NullKeyspace_Throws()
    {
        var value = ConsulStates.WriteRecord(Key, Data);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulStates.ReadRecord(null!, value)
        );

        Assert.Equal("keyspace", exception.ParamName);
    }

    [Theory]
    [InlineData("""{"v":1,"key":[{"t":"a"}],"count":0}""")]
    [InlineData("""{"v":1,"key":[],"count":0,"record":"AQI="}""")]
    [InlineData("""{"v":1,"key":[{"t":"a"}],"count":0,"depth":2,"record":"AQI="}""")]
    [InlineData("""{"v":1,"key":[{}],"count":0,"record":"AQI="}""")]
    [InlineData("""{"v":1,"key":[null],"count":0,"record":"AQI="}""")]
    public void ReadRecord_ValueWithoutAValidRecord_ThrowsUnavailableNotAppliedWithTheUnreadableMessage(
        string text
    )
    {
        var value = BytesOf(text);

        var exception = Assert.Throws<CoordinationException>(() =>
            ConsulStates.ReadRecord(Keyspace, value)
        );

        AssertUnreadable(exception);
    }

    #endregion
}
