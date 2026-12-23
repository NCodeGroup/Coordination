// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Ownership.Tests;

public sealed class ConsulGrantOutcomeTests
{
    private const string GrantPath = "ncode-coordination/prod/ttcell/_l/tres/";

    private const ulong StoredIndex = 7;

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static CoordinationKey Resource { get; } = Keyspace.CreateKey("res");

    private static OwnerToken Owner { get; } = new("own1");

    private static FencingToken Token { get; } = new((long)StoredIndex);

    private static ConsulKvEntry Holder { get; } =
        new()
        {
            Key = GrantPath,
            Value = ConsulStates.WriteGrant(Resource, Owner, ReadOnlyMemory<byte>.Empty),
            CreateIndex = StoredIndex,
            ModifyIndex = StoredIndex,
        };

    #region Held Property Tests

    [Fact]
    public void Held_Always_IsHeldWithoutAGrant()
    {
        var outcome = ConsulGrantOutcome.Held;

        Assert.Equal(LeaseAcquireStatus.Held, outcome.Status);
        Assert.Null(outcome.Token);
        Assert.Null(outcome.Owner);
        Assert.Null(outcome.Holder);
    }

    #endregion

    #region SessionEnded Property Tests

    [Fact]
    public void SessionEnded_Always_IsSessionEndedWithoutAGrant()
    {
        var outcome = ConsulGrantOutcome.SessionEnded;

        Assert.Equal(LeaseAcquireStatus.SessionEnded, outcome.Status);
        Assert.Null(outcome.Token);
        Assert.Null(outcome.Owner);
        Assert.Null(outcome.Holder);
    }

    #endregion

    #region Created Tests

    [Fact]
    public void Created_TokenAndOwner_IsAcquiredWithThem()
    {
        var outcome = ConsulGrantOutcome.Created(Token, Owner);

        Assert.Equal(LeaseAcquireStatus.Acquired, outcome.Status);
        Assert.Same(Token, outcome.Token);
        Assert.Same(Owner, outcome.Owner);
    }

    [Fact]
    public void Created_TokenAndOwner_HoldsNoKey()
    {
        var outcome = ConsulGrantOutcome.Created(Token, Owner);

        Assert.Null(outcome.Holder);
    }

    [Fact]
    public void Created_NullToken_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulGrantOutcome.Created(null!, Owner)
        );

        Assert.Equal("token", exception.ParamName);
    }

    [Fact]
    public void Created_NullOwner_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulGrantOutcome.Created(Token, null!)
        );

        Assert.Equal("owner", exception.ParamName);
    }

    #endregion

    #region Holding Tests

    [Fact]
    public void Holding_Key_IsAcquiredWithTheKeysGrant()
    {
        var outcome = ConsulGrantOutcome.Holding(Holder);

        Assert.Equal(LeaseAcquireStatus.Acquired, outcome.Status);
        Assert.Equal(Token, outcome.Token);
        Assert.Equal(Owner, outcome.Owner);
    }

    [Fact]
    public void Holding_Key_KeepsTheKey()
    {
        var outcome = ConsulGrantOutcome.Holding(Holder);

        Assert.Same(Holder, outcome.Holder);
    }

    [Fact]
    public void Holding_NullHolder_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulGrantOutcome.Holding(null!)
        );

        Assert.Equal("holder", exception.ParamName);
    }

    [Fact]
    public void Holding_KeyTheProviderDidNotWrite_ThrowsUnavailable()
    {
        var foreign = new ConsulKvEntry
        {
            Key = GrantPath,
            Value = "{}"u8.ToArray(),
            CreateIndex = StoredIndex,
        };

        var exception = Assert.Throws<CoordinationException>(() =>
            ConsulGrantOutcome.Holding(foreign)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
    }

    #endregion
}
