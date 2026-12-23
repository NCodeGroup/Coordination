// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Notifications.Tests;

public sealed class ConsulTopicTests
{
    private const string TopicPath = "ncode-coordination/prod/ttcell/_n/ttopic/";

    private const ulong StoredIndex = 7;

    private const long FirstNumber = 1;

    private const long PairCount = 2;

    private const long LaterCount = 5;

    private const int Kept = 3;

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static CoordinationKey Topic { get; } = Keyspace.CreateKey("topic");

    private static byte[] First { get; } = "m1"u8.ToArray();

    private static byte[] Second { get; } = "m2"u8.ToArray();

    private static byte[] Third { get; } = "m3"u8.ToArray();

    private static byte[] Fourth { get; } = "m4"u8.ToArray();

    private static byte[] Fifth { get; } = "m5"u8.ToArray();

    private static ConsulKvEntry Stored(long count, params byte[][] messages)
    {
        var value = ConsulStates.WriteTopic(Topic, count, messages);

        return new ConsulKvEntry
        {
            Key = TopicPath,
            Value = value,
            ModifyIndex = StoredIndex,
        };
    }

    private static ConsulKvEntry StoredText(string text)
    {
        var value = Encoding.UTF8.GetBytes(text);

        return new ConsulKvEntry
        {
            Key = TopicPath,
            Value = value,
            ModifyIndex = StoredIndex,
        };
    }

    private static void AssertUnreadable(CoordinationException exception)
    {
        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(ConsulStates.UnreadableMessage, exception.Message);
    }

    #region Empty Property Tests

    [Fact]
    public void Empty_Always_HasCountZero()
    {
        Assert.Equal(0, ConsulTopic.Empty.Count);
    }

    [Fact]
    public void Empty_Always_KeepsNoMessage()
    {
        Assert.Empty(ConsulTopic.Empty.Messages);
    }

    #endregion

    #region Oldest Property Tests

    [Fact]
    public void Oldest_TopicWithoutMessages_IsTheNumberAfterTheLast()
    {
        Assert.Equal(FirstNumber, ConsulTopic.Empty.Oldest);
    }

    [Fact]
    public void Oldest_TopicThatKeepsMessages_IsTheNumberOfTheFirstKept()
    {
        var stored = Stored(LaterCount, Fourth, Fifth);

        var topic = ConsulTopic.Read(stored);

        Assert.Equal(LaterCount - 1, topic.Oldest);
    }

    #endregion

    #region Of Tests

    [Fact]
    public void Of_NullRead_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => ConsulTopic.Of(null!));

        Assert.Equal("found", exception.ParamName);
    }

    [Fact]
    public void Of_ReadOfAnAbsentKey_IsTheEmptyTopic()
    {
        var found = new ConsulKvRead([], StoredIndex);

        var topic = ConsulTopic.Of(found);

        Assert.Same(ConsulTopic.Empty, topic);
    }

    [Fact]
    public void Of_ReadOfTheKey_ReadsItsCount()
    {
        var stored = Stored(PairCount, First, Second);
        var found = new ConsulKvRead([stored], StoredIndex);

        var topic = ConsulTopic.Of(found);

        Assert.Equal(PairCount, topic.Count);
    }

    #endregion

    #region Read Tests

    [Fact]
    public void Read_AbsentKey_IsTheEmptyTopic()
    {
        var topic = ConsulTopic.Read(null);

        Assert.Same(ConsulTopic.Empty, topic);
    }

    [Fact]
    public void Read_WrittenTopic_ReadsItsCount()
    {
        var stored = Stored(PairCount, First, Second);

        var topic = ConsulTopic.Read(stored);

        Assert.Equal(PairCount, topic.Count);
    }

    [Fact]
    public void Read_WrittenTopic_ReadsItsMessagesOldestFirst()
    {
        var stored = Stored(PairCount, First, Second);

        var topic = ConsulTopic.Read(stored);

        Assert.Equal(2, topic.Messages.Length);
        Assert.Equal(First, topic.Messages[0]);
        Assert.Equal(Second, topic.Messages[1]);
    }

    [Fact]
    public void Read_TopicThatKeepsNoMessage_ReadsNone()
    {
        var stored = Stored(PairCount);

        var topic = ConsulTopic.Read(stored);

        Assert.Empty(topic.Messages);
    }

    [Fact]
    public void Read_PayloadAtTheLimit_ReadsIt()
    {
        var payload = new byte[CoordinationLimits.MaxPayloadLength];
        var stored = Stored(FirstNumber, payload);

        var topic = ConsulTopic.Read(stored);

        var message = Assert.Single(topic.Messages);
        Assert.Equal(CoordinationLimits.MaxPayloadLength, message.Length);
    }

    [Fact]
    public void Read_PayloadOneByteOverTheLimit_ThrowsUnavailableNotAppliedWithTheUnreadableMessage()
    {
        var payload = new byte[CoordinationLimits.MaxPayloadLength + 1];
        var stored = Stored(FirstNumber, payload);

        var exception = Assert.Throws<CoordinationException>(() => ConsulTopic.Read(stored));

        AssertUnreadable(exception);
    }

    [Fact]
    public void Read_ValueWithoutMessages_ThrowsUnavailableNotAppliedWithTheUnreadableMessage()
    {
        var stored = StoredText("""{"v":1,"key":[{"t":"topic"}],"count":3}""");

        var exception = Assert.Throws<CoordinationException>(() => ConsulTopic.Read(stored));

        AssertUnreadable(exception);
    }

    [Theory]
    [InlineData("""{"v":1,"key":[{"t":"topic"}],"count":1,"messages":["AQ==","Ag=="]}""")]
    [InlineData("""{"v":1,"key":[{"t":"topic"}],"count":-1,"messages":[]}""")]
    [InlineData("""{"v":1,"key":[{"t":"topic"}],"count":1,"messages":[null]}""")]
    [InlineData("""{"v":2,"key":[{"t":"topic"}],"count":1,"messages":["AQ=="]}""")]
    public void Read_ValueWithoutAValidTopic_ThrowsUnavailableNotAppliedWithTheUnreadableMessage(
        string text
    )
    {
        var stored = StoredText(text);

        var exception = Assert.Throws<CoordinationException>(() => ConsulTopic.Read(stored));

        AssertUnreadable(exception);
    }

    #endregion

    #region Append Tests

    [Fact]
    public void Append_NullPayload_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulTopic.Empty.Append(null!, Kept)
        );

        Assert.Equal("payload", exception.ParamName);
    }

    [Fact]
    public void Append_NoMessageKept_Throws()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            ConsulTopic.Empty.Append(First, 0)
        );

        Assert.Equal("kept", exception.ParamName);
    }

    [Fact]
    public void Append_ToTheEmptyTopic_NumbersTheMessageOne()
    {
        var topic = ConsulTopic.Empty.Append(First, Kept);

        Assert.Equal(FirstNumber, topic.Count);
    }

    [Fact]
    public void Append_ToTheEmptyTopic_KeepsTheMessageAlone()
    {
        var topic = ConsulTopic.Empty.Append(First, Kept);

        var message = Assert.Single(topic.Messages);
        Assert.Equal(First, message);
    }

    [Fact]
    public void Append_BelowTheLimit_KeepsEveryMessageAndTheNewOneLast()
    {
        var stored = Stored(PairCount, First, Second);
        var current = ConsulTopic.Read(stored);

        var topic = current.Append(Third, Kept);

        Assert.Equal(PairCount + 1, topic.Count);
        Assert.Equal(Kept, topic.Messages.Length);
        Assert.Equal(First, topic.Messages[0]);
        Assert.Equal(Third, topic.Messages[^1]);
    }

    [Fact]
    public void Append_AtTheLimit_DropsTheOldestMessage()
    {
        var stored = Stored(Kept, First, Second, Third);
        var current = ConsulTopic.Read(stored);

        var topic = current.Append(Fourth, Kept);

        Assert.Equal(Kept + 1, topic.Count);
        Assert.Equal(Kept, topic.Messages.Length);
        Assert.Equal(Second, topic.Messages[0]);
        Assert.Equal(Fourth, topic.Messages[^1]);
    }

    [Fact]
    public void Append_OneMessageKept_KeepsTheNewMessageAlone()
    {
        var stored = Stored(PairCount, First, Second);
        var current = ConsulTopic.Read(stored);

        var topic = current.Append(Third, 1);

        var message = Assert.Single(topic.Messages);
        Assert.Equal(Third, message);
    }

    #endregion

    #region Write Tests

    [Fact]
    public void Write_Topic_WritesItsCountAndMessages()
    {
        var expected = ConsulStates.WriteTopic(Topic, FirstNumber, [First]);
        var topic = ConsulTopic.Empty.Append(First, Kept);

        var value = topic.Write(Topic);

        Assert.Equal(expected, value);
    }

    [Fact]
    public void Write_NullTopic_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => ConsulTopic.Empty.Write(null!));

        Assert.Equal("topic", exception.ParamName);
    }

    #endregion
}
