// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Sessions.Tests;

public sealed class EtcdSessionIdsTests
{
    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    #region Format Tests

    [Theory]
    [InlineData(0xabL, "00000000000000ab")]
    [InlineData(long.MaxValue, "7fffffffffffffff")]
    public void Format_Lease_IsSixteenLowercaseHexDigits(long lease, string expected)
    {
        var id = EtcdSessionIds.Format(lease);

        Assert.Equal(expected, id);
    }

    #endregion

    #region Create Tests

    [Fact]
    public void Create_Lease_IsTheKeyspaceAndTheLeasesHexDigits()
    {
        var session = EtcdSessionIds.Create(Keyspace, 0xab);

        Assert.Equal(Keyspace, session.Keyspace);
        Assert.Equal("00000000000000ab", session.Value);
    }

    #endregion

    #region TryParse Tests

    [Fact]
    public void TryParse_IdOfTheKeyspace_ReadsTheLease()
    {
        var session = new SessionId(Keyspace, "00000000000000ab");

        var parsed = EtcdSessionIds.TryParse(session, Keyspace, out var lease);

        Assert.True(parsed);
        Assert.Equal(0xab, lease);
    }

    [Fact]
    public void TryParse_IdOfAnotherKeyspace_IsFalse()
    {
        var other = new Keyspace("prod", "other");
        var session = new SessionId(other, "00000000000000ab");

        var parsed = EtcdSessionIds.TryParse(session, Keyspace, out var lease);

        Assert.False(parsed);
        Assert.Equal(0, lease);
    }

    [Theory]
    [InlineData("session-1")]
    [InlineData("00000000000000AB")]
    [InlineData("0000000000000000")]
    [InlineData("ffffffffffffffff")]
    public void TryParse_IdThatNamesNoLease_IsFalse(string id)
    {
        var session = new SessionId(Keyspace, id);

        var parsed = EtcdSessionIds.TryParse(session, Keyspace, out var lease);

        Assert.False(parsed);
        Assert.Equal(0, lease);
    }

    [Fact]
    public void TryParse_NullSession_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            EtcdSessionIds.TryParse(null!, Keyspace, out _)
        );

        Assert.Equal("session", exception.ParamName);
    }

    [Fact]
    public void TryParse_NullKeyspace_Throws()
    {
        var session = new SessionId(Keyspace, "00000000000000ab");

        var exception = Assert.Throws<ArgumentNullException>(() =>
            EtcdSessionIds.TryParse(session, null!, out _)
        );

        Assert.Equal("keyspace", exception.ParamName);
    }

    #endregion
}
