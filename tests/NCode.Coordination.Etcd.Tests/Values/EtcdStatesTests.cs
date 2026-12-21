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

    #region SegmentsOf Tests

    [Fact]
    public void SegmentsOf_NullKey_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => EtcdStates.SegmentsOf(null!));

        Assert.Equal("key", exception.ParamName);
    }

    #endregion

    #region Serialize Tests

    [Fact]
    public void Serialize_GrantOfASlot_WritesTheOwnerTheSlotAndTheCapacity()
    {
        var key = Keyspace.CreateKey("a");
        var segments = EtcdStates.SegmentsOf(key);
        var state = new EtcdState
        {
            Version = EtcdStates.CurrentVersion,
            Key = segments,
            Owner = "o1",
            Slot = 1,
            Capacity = 2,
        };

        var value = EtcdStates.Serialize(state);

        var json = Encoding.UTF8.GetString(value);
        Assert.Equal(
            "{\"v\":1,\"key\":[{\"t\":\"a\"}],\"count\":0,\"owner\":\"o1\",\"slot\":1,\"capacity\":2}",
            json
        );
    }

    [Fact]
    public void Serialize_NullState_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => EtcdStates.Serialize(null!));

        Assert.Equal("state", exception.ParamName);
    }

    #endregion

    #region WriteMarker Tests

    [Fact]
    public void WriteMarker_Always_WritesTheVersionAlone()
    {
        var value = EtcdStates.WriteMarker();

        var json = Encoding.UTF8.GetString(value);
        Assert.Equal("{\"v\":1,\"key\":[],\"count\":0}", json);
    }

    #endregion

    #region ReadOwner Tests

    [Fact]
    public void ReadOwner_StateWithAnOwner_ReadsTheOwnerToken()
    {
        var state = new EtcdState { Version = EtcdStates.CurrentVersion, Owner = "o1" };

        var owner = EtcdStates.ReadOwner(state);

        Assert.Equal("o1", owner.Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("o 1")]
    public void ReadOwner_StateWithoutAValidOwner_ThrowsUnavailable(string? owner)
    {
        var state = new EtcdState { Version = EtcdStates.CurrentVersion, Owner = owner };

        var exception = Assert.Throws<CoordinationException>(() => EtcdStates.ReadOwner(state));

        AssertUnreadable(exception);
    }

    [Fact]
    public void ReadOwner_NullState_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => EtcdStates.ReadOwner(null!));

        Assert.Equal("state", exception.ParamName);
    }

    #endregion

    #region ReadSlot Tests

    [Theory]
    [InlineData(1, 2)]
    [InlineData(0, 1)]
    [InlineData(1023, 1024)]
    public void ReadSlot_StateOfASlot_ReadsTheSlotAndTheCapacity(
        int expectedSlot,
        int expectedCapacity
    )
    {
        var state = new EtcdState
        {
            Version = EtcdStates.CurrentVersion,
            Slot = expectedSlot,
            Capacity = expectedCapacity,
        };

        var (slot, capacity) = EtcdStates.ReadSlot(state);

        Assert.Equal(expectedSlot, slot);
        Assert.Equal(expectedCapacity, capacity);
    }

    [Theory]
    [InlineData(null, 2)]
    [InlineData(0, null)]
    [InlineData(-1, 2)]
    [InlineData(2, 2)]
    [InlineData(0, 0)]
    [InlineData(0, 1025)]
    public void ReadSlot_StateWithoutAValidSlot_ThrowsUnavailable(int? slot, int? capacity)
    {
        var state = new EtcdState
        {
            Version = EtcdStates.CurrentVersion,
            Slot = slot,
            Capacity = capacity,
        };

        var exception = Assert.Throws<CoordinationException>(() => EtcdStates.ReadSlot(state));

        AssertUnreadable(exception);
    }

    [Fact]
    public void ReadSlot_NullState_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => EtcdStates.ReadSlot(null!));

        Assert.Equal("state", exception.ParamName);
    }

    #endregion

    #region ReadLeaderValue Tests

    [Fact]
    public void ReadLeaderValue_StateOfALeader_ReadsItsValue()
    {
        var state = new EtcdState { Version = EtcdStates.CurrentVersion, Data = [1, 2] };

        var value = EtcdStates.ReadLeaderValue(state);

        Assert.Equal([1, 2], value);
    }

    [Fact]
    public void ReadLeaderValue_StateWithoutAValue_ThrowsUnavailable()
    {
        var state = new EtcdState { Version = EtcdStates.CurrentVersion };

        var exception = Assert.Throws<CoordinationException>(() =>
            EtcdStates.ReadLeaderValue(state)
        );

        AssertUnreadable(exception);
    }

    [Fact]
    public void ReadLeaderValue_NullState_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            EtcdStates.ReadLeaderValue(null!)
        );

        Assert.Equal("state", exception.ParamName);
    }

    #endregion

    #region ReadPayload Tests

    [Fact]
    public void ReadPayload_StateOfATopic_ReadsItsPayload()
    {
        var state = new EtcdState { Version = EtcdStates.CurrentVersion, Data = [1, 2] };

        var payload = EtcdStates.ReadPayload(state);

        Assert.Equal([1, 2], payload);
    }

    [Fact]
    public void ReadPayload_APayloadAtTheLimit_ReadsIt()
    {
        var data = new byte[CoordinationLimits.MaxPayloadLength];
        var state = new EtcdState { Version = EtcdStates.CurrentVersion, Data = data };

        var payload = EtcdStates.ReadPayload(state);

        Assert.Same(data, payload);
    }

    [Fact]
    public void ReadPayload_APayloadOverTheLimit_ThrowsUnavailable()
    {
        var data = new byte[CoordinationLimits.MaxPayloadLength + 1];
        var state = new EtcdState { Version = EtcdStates.CurrentVersion, Data = data };

        var exception = Assert.Throws<CoordinationException>(() => EtcdStates.ReadPayload(state));

        AssertUnreadable(exception);
    }

    [Fact]
    public void ReadPayload_StateWithoutAPayload_ThrowsUnavailable()
    {
        var state = new EtcdState { Version = EtcdStates.CurrentVersion };

        var exception = Assert.Throws<CoordinationException>(() => EtcdStates.ReadPayload(state));

        AssertUnreadable(exception);
    }

    [Fact]
    public void ReadPayload_NullState_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => EtcdStates.ReadPayload(null!));

        Assert.Equal("state", exception.ParamName);
    }

    #endregion

    #region ReadGroupMember Tests

    [Fact]
    public void ReadGroupMember_StateOfAMember_ReadsItsNodeAddressAndMetadata()
    {
        var session = new SessionId(Keyspace, "00000000000000ab");
        var state = new EtcdState
        {
            Version = EtcdStates.CurrentVersion,
            Node = "a",
            Address = "10.0.0.4:5000",
            Metadata = new Dictionary<string, string> { ["conformance.zone"] = "a" },
        };

        var member = EtcdStates.ReadGroupMember(state, session);

        Assert.Equal(session, member.Session);
        Assert.Equal("a", member.NodeId);
        Assert.Equal("10.0.0.4:5000", member.Address);
        Assert.Equal("a", member.Metadata["conformance.zone"]);
    }

    [Fact]
    public void ReadGroupMember_StateWithoutMetadata_ReadsNone()
    {
        var session = new SessionId(Keyspace, "00000000000000ab");
        var state = new EtcdState
        {
            Version = EtcdStates.CurrentVersion,
            Node = "a",
            Address = "10.0.0.4:5000",
        };

        var member = EtcdStates.ReadGroupMember(state, session);

        Assert.Empty(member.Metadata);
    }

    [Theory]
    [InlineData(null, "10.0.0.4:5000")]
    [InlineData("a", null)]
    [InlineData("a b", "10.0.0.4:5000")]
    [InlineData("a", " ")]
    public void ReadGroupMember_StateWithoutAValidMember_ThrowsUnavailable(
        string? node,
        string? address
    )
    {
        var session = new SessionId(Keyspace, "00000000000000ab");
        var state = new EtcdState
        {
            Version = EtcdStates.CurrentVersion,
            Node = node,
            Address = address,
        };

        var exception = Assert.Throws<CoordinationException>(() =>
            EtcdStates.ReadGroupMember(state, session)
        );

        AssertUnreadable(exception);
    }

    [Fact]
    public void ReadGroupMember_NullState_Throws()
    {
        var session = new SessionId(Keyspace, "00000000000000ab");

        var exception = Assert.Throws<ArgumentNullException>(() =>
            EtcdStates.ReadGroupMember(null!, session)
        );

        Assert.Equal("state", exception.ParamName);
    }

    [Fact]
    public void ReadGroupMember_NullSession_Throws()
    {
        var state = new EtcdState
        {
            Version = EtcdStates.CurrentVersion,
            Node = "a",
            Address = "10.0.0.4:5000",
        };

        var exception = Assert.Throws<ArgumentNullException>(() =>
            EtcdStates.ReadGroupMember(state, null!)
        );

        Assert.Equal("session", exception.ParamName);
    }

    #endregion
}
