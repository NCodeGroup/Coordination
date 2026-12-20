// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text;

namespace NCode.Coordination.Etcd.Values.Tests;

public sealed class EtcdStatesTests
{
    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    public static TheoryData<KeySegment> Members => new() { "m1", -5L, Guid.NewGuid() };

    private static byte[]? Bytes(string? json)
    {
        return json is null ? null : Encoding.UTF8.GetBytes(json);
    }

    private static void AssertUnreadable(CoordinationException exception)
    {
        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdStates.UnreadableMessage, exception.Message);
    }

    #region Write Tests

    [Fact]
    public void Write_PartitionedKeyAndCount_WritesTheSegmentsAndTheCount()
    {
        var key = Keyspace.CreateKey("a", 2L) with { PartitionDepth = 1 };

        var value = EtcdStates.Write(key, 3);

        var json = Encoding.UTF8.GetString(value);

        Assert.Equal("{\"v\":1,\"key\":[{\"t\":\"a\"},{\"n\":2}],\"count\":3}", json);
    }

    [Fact]
    public void Write_NullKey_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => EtcdStates.Write(null!));

        Assert.Equal("key", exception.ParamName);
    }

    #endregion

    #region Read Tests

    [Fact]
    public void Read_WrittenValue_ReadsTheCount()
    {
        var key = Keyspace.CreateKey("a");
        var value = EtcdStates.Write(key, long.MaxValue);

        var state = EtcdStates.Read(value);

        Assert.Equal(long.MaxValue, state.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"v\":2,\"count\":1}")]
    [InlineData("null")]
    public void Read_ValueTheProviderDidNotWrite_ThrowsUnavailable(string? json)
    {
        var value = Bytes(json);

        var exception = Assert.Throws<CoordinationException>(() => EtcdStates.Read(value));

        AssertUnreadable(exception);
    }

    #endregion

    #region ReadMember Tests

    [Theory]
    [MemberData(nameof(Members))]
    public void ReadMember_WrittenMember_ReadsTheSegment(KeySegment member)
    {
        var key = Keyspace.CreateKey("a");
        var value = EtcdStates.Write(key, member: member);

        var read = EtcdStates.ReadMember(value);

        Assert.Equal(member, read);
    }

    [Theory]
    [InlineData("{\"v\":1}")]
    [InlineData("{\"v\":1,\"member\":{}}")]
    [InlineData("{\"v\":1,\"member\":{\"t\":\"a\",\"n\":1}}")]
    [InlineData("{\"v\":1,\"member\":{\"t\":\"\"}}")]
    public void ReadMember_ValueWithoutOneValidMember_ThrowsUnavailable(string json)
    {
        var value = Bytes(json);

        var exception = Assert.Throws<CoordinationException>(() => EtcdStates.ReadMember(value));

        AssertUnreadable(exception);
    }

    #endregion
}
