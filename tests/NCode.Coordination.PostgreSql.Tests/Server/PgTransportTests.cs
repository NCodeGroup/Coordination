// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Npgsql;

namespace NCode.Coordination.PostgreSql.Server.Tests;

public sealed class PgTransportTests
{
    #region IsLocalHost Tests

    [Theory]
    [InlineData("localhost")]
    [InlineData("LOCALHOST")]
    [InlineData("127.0.0.1")]
    [InlineData("127.10.20.30")]
    [InlineData("::1")]
    [InlineData("127.0.0.1:5432")]
    [InlineData("localhost:5433")]
    [InlineData("[::1]:5432")]
    [InlineData("/var/run/postgresql")]
    public void IsLocalHost_LocalHost_ReturnsTrue(string host)
    {
        var result = PgTransport.IsLocalHost(host);

        Assert.True(result);
    }

    [Theory]
    [InlineData("db.internal")]
    [InlineData("db.internal:5432")]
    [InlineData("10.0.0.1")]
    [InlineData("128.0.0.1")]
    [InlineData("192.168.1.10:5432")]
    [InlineData("[2001:db8::1]:5432")]
    [InlineData("localhost.example")]
    [InlineData("")]
    public void IsLocalHost_RemoteHost_ReturnsFalse(string host)
    {
        var result = PgTransport.IsLocalHost(host);

        Assert.False(result);
    }

    [Fact]
    public void IsLocalHost_NullHost_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => PgTransport.IsLocalHost(null!));
    }

    #endregion

    #region IsProtected Tests

    [Theory]
    [InlineData("Host=db.internal;SSL Mode=Require")]
    [InlineData("Host=db.internal;SSL Mode=VerifyCA")]
    [InlineData("Host=db.internal;SSL Mode=VerifyFull")]
    [InlineData("Host=127.0.0.1;SSL Mode=Disable")]
    [InlineData("Host=localhost,127.0.0.2:5433")]
    [InlineData("Host=/var/run/postgresql")]
    public void IsProtected_EncryptedOrLocal_ReturnsTrue(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);

        var result = PgTransport.IsProtected(builder);

        Assert.True(result);
    }

    [Theory]
    [InlineData("Host=db.internal")]
    [InlineData("Host=db.internal;SSL Mode=Prefer")]
    [InlineData("Host=db.internal;SSL Mode=Allow")]
    [InlineData("Host=db.internal;SSL Mode=Disable")]
    [InlineData("Host=localhost,db.internal:5432")]
    public void IsProtected_UnencryptedRemote_ReturnsFalse(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);

        var result = PgTransport.IsProtected(builder);

        Assert.False(result);
    }

    [Fact]
    public void IsProtected_NoHost_ReturnsFalse()
    {
        var builder = new NpgsqlConnectionStringBuilder("Username=u;Database=coordination");

        var result = PgTransport.IsProtected(builder);

        Assert.False(result);
    }

    [Fact]
    public void IsProtected_NullConnectionString_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => PgTransport.IsProtected(null!));
    }

    #endregion

    #region IsAllowed Tests

    [Theory]
    [InlineData("Host=db.internal", true, true)]
    [InlineData("Host=db.internal", false, false)]
    [InlineData("Host=127.0.0.1", false, true)]
    public void IsAllowed_ConnectionStringAndOption_ReturnsWhetherAllowed(
        string connectionString,
        bool allowUnencrypted,
        bool expected
    )
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);

        var result = PgTransport.IsAllowed(builder, allowUnencrypted);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void IsAllowed_NullConnectionString_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
            PgTransport.IsAllowed(null!, allowUnencrypted: true)
        );
    }

    #endregion
}
