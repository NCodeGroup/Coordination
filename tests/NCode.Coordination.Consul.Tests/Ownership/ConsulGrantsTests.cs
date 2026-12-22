// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Ownership.Tests;

public sealed class ConsulGrantsTests
{
    private const ulong CreateIndex = 7;

    private const ulong OtherIndex = 8;

    private const string NoIndexMessage =
        "Consul applied the grant but named no index at which it created the grant's key, so its fencing token is unknown.";

    private const string UnreadableMessage =
        "A value under the provider's key prefix in Consul isn't one the provider wrote, so the operation stopped.";

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static CoordinationKey Resource { get; } = Keyspace.CreateKey("res");

    private static OwnerToken Owner { get; } = new("own1");

    private static OwnerToken OtherOwner { get; } = new("own2");

    private static FencingToken Token { get; } = new((long)CreateIndex);

    private static byte[] Value { get; } = ConsulStates.WriteGrant(Resource, Owner);

    private static byte[] Foreign { get; } = Encoding.UTF8.GetBytes("not json");

    private static ConsulKvEntry EntryOf(byte[] value, ulong createIndex) =>
        new() { Value = value, CreateIndex = createIndex };

    private static void AssertUnreadable(CoordinationException exception)
    {
        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(UnreadableMessage, exception.Message);
    }

    #region CreatedAt Tests

    [Fact]
    public void CreatedAt_Index_IsTheFencingToken()
    {
        var token = ConsulGrants.CreatedAt(CreateIndex);

        Assert.Equal(Token, token);
    }

    [Theory]
    [InlineData(0UL)]
    [InlineData(ulong.MaxValue)]
    public void CreatedAt_IndexOfNoFencingToken_ThrowsUnavailableOutcomeUnknownWithTheNoIndexMessage(
        ulong index
    )
    {
        var exception = Assert.Throws<CoordinationException>(() => ConsulGrants.CreatedAt(index));

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
        Assert.Equal(NoIndexMessage, exception.Message);
    }

    #endregion

    #region ReadGrant Tests

    [Fact]
    public void ReadGrant_KeyOfAGrant_ReadsItsCreateIndexAsItsFencingToken()
    {
        var stored = EntryOf(Value, CreateIndex);

        var (token, _) = ConsulGrants.ReadGrant(stored);

        Assert.Equal(Token, token);
    }

    [Fact]
    public void ReadGrant_KeyOfAGrant_ReadsItsOwnerToken()
    {
        var stored = EntryOf(Value, CreateIndex);

        var (_, owner) = ConsulGrants.ReadGrant(stored);

        Assert.Equal(Owner, owner);
    }

    [Theory]
    [InlineData(0UL)]
    [InlineData(ulong.MaxValue)]
    public void ReadGrant_KeyCreatedAtNoIndexOfAFencingToken_ThrowsUnavailableNotAppliedWithTheUnreadableMessage(
        ulong index
    )
    {
        var stored = EntryOf(Value, index);

        var exception = Assert.Throws<CoordinationException>(() => ConsulGrants.ReadGrant(stored));

        AssertUnreadable(exception);
    }

    [Fact]
    public void ReadGrant_ValueTheProviderDidNotWrite_ThrowsUnavailableNotAppliedWithTheUnreadableMessage()
    {
        var stored = EntryOf(Foreign, CreateIndex);

        var exception = Assert.Throws<CoordinationException>(() => ConsulGrants.ReadGrant(stored));

        AssertUnreadable(exception);
    }

    [Fact]
    public void ReadGrant_NullStored_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => ConsulGrants.ReadGrant(null!));

        Assert.Equal("stored", exception.ParamName);
    }

    #endregion

    #region Holds Tests

    [Fact]
    public void Holds_KeyOfTheGrant_ReturnsTrue()
    {
        var stored = EntryOf(Value, CreateIndex);

        var holds = ConsulGrants.Holds(stored, Token, Owner);

        Assert.True(holds);
    }

    [Fact]
    public void Holds_KeyCreatedAtAnotherIndex_ReturnsFalse()
    {
        var stored = EntryOf(Value, OtherIndex);

        var holds = ConsulGrants.Holds(stored, Token, Owner);

        Assert.False(holds);
    }

    [Fact]
    public void Holds_KeyOfAnotherOwner_ReturnsFalse()
    {
        var stored = EntryOf(Value, CreateIndex);

        var holds = ConsulGrants.Holds(stored, Token, OtherOwner);

        Assert.False(holds);
    }

    [Fact]
    public void Holds_KeyCreatedAtAnotherIndexWithAValueTheProviderDidNotWrite_ReturnsFalse()
    {
        var stored = EntryOf(Foreign, OtherIndex);

        var holds = ConsulGrants.Holds(stored, Token, Owner);

        Assert.False(holds);
    }

    [Fact]
    public void Holds_ValueTheProviderDidNotWrite_ThrowsUnavailableNotAppliedWithTheUnreadableMessage()
    {
        var stored = EntryOf(Foreign, CreateIndex);

        var exception = Assert.Throws<CoordinationException>(() =>
            ConsulGrants.Holds(stored, Token, Owner)
        );

        AssertUnreadable(exception);
    }

    [Fact]
    public void Holds_NullStored_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulGrants.Holds(null!, Token, Owner)
        );

        Assert.Equal("stored", exception.ParamName);
    }

    [Fact]
    public void Holds_NullToken_Throws()
    {
        var stored = EntryOf(Value, CreateIndex);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulGrants.Holds(stored, null!, Owner)
        );

        Assert.Equal("token", exception.ParamName);
    }

    [Fact]
    public void Holds_NullOwner_Throws()
    {
        var stored = EntryOf(Value, CreateIndex);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulGrants.Holds(stored, Token, null!)
        );

        Assert.Equal("owner", exception.ParamName);
    }

    #endregion
}
