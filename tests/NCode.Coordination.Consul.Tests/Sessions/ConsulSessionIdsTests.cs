// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Sessions.Tests;

public sealed class ConsulSessionIdsTests
{
    private const string Id = "0ddbea7d-4e4a-8513-5874-b4f82890d678";

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static Keyspace OtherKeyspace { get; } = new("prod", "other");

    #region TryParse Tests

    [Fact]
    public void TryParse_IdOfTheKeyspace_ReturnsTrue()
    {
        var session = new SessionId(Keyspace, Id);

        var parsed = ConsulSessionIds.TryParse(session, Keyspace, out _);

        Assert.True(parsed);
    }

    [Fact]
    public void TryParse_IdOfTheKeyspace_ReadsTheId()
    {
        var session = new SessionId(Keyspace, Id);

        ConsulSessionIds.TryParse(session, Keyspace, out var id);

        Assert.Equal(Id, id);
    }

    [Fact]
    public void TryParse_SessionOfAnotherKeyspace_ReturnsFalseWithoutAnId()
    {
        var session = new SessionId(OtherKeyspace, Id);

        var parsed = ConsulSessionIds.TryParse(session, Keyspace, out var id);

        Assert.False(parsed);
        Assert.Null(id);
    }

    [Theory]
    [InlineData("conformance-unknown")]
    [InlineData("0DDBEA7D-4E4A-8513-5874-B4F82890D678")]
    [InlineData("0ddbea7d4e4a85135874b4f82890d678")]
    [InlineData("{0ddbea7d-4e4a-8513-5874-b4f82890d678}")]
    public void TryParse_ValueThatIsNotAnIdAsConsulWritesIt_ReturnsFalseWithoutAnId(string value)
    {
        var session = new SessionId(Keyspace, value);

        var parsed = ConsulSessionIds.TryParse(session, Keyspace, out var id);

        Assert.False(parsed);
        Assert.Null(id);
    }

    [Fact]
    public void TryParse_NullSession_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulSessionIds.TryParse(null!, Keyspace, out _)
        );

        Assert.Equal("session", exception.ParamName);
    }

    [Fact]
    public void TryParse_NullKeyspace_Throws()
    {
        var session = new SessionId(Keyspace, Id);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulSessionIds.TryParse(session, null!, out _)
        );

        Assert.Equal("keyspace", exception.ParamName);
    }

    #endregion

    #region IsId Tests

    [Fact]
    public void IsId_IdAsConsulWritesIt_ReturnsTrue()
    {
        var isId = ConsulSessionIds.IsId(Id);

        Assert.True(isId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("conformance-unknown")]
    [InlineData("0DDBEA7D-4E4A-8513-5874-B4F82890D678")]
    [InlineData("0ddbea7d4e4a85135874b4f82890d678")]
    public void IsId_TextThatIsNotAnIdAsConsulWritesIt_ReturnsFalse(string? value)
    {
        var isId = ConsulSessionIds.IsId(value);

        Assert.False(isId);
    }

    #endregion
}
