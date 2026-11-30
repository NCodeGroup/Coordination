// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Sockets;

namespace NCode.Coordination.Resp.Server.Tests;

public sealed class RespTransportTests
{
    #region IsLocal Tests

    [Theory]
    [InlineData("localhost")]
    [InlineData("LOCALHOST")]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public void IsLocal_LocalHostName_ReturnsTrue(string host)
    {
        Assert.True(RespTransport.IsLocal(new DnsEndPoint(host, 6379)));
    }

    [Theory]
    [InlineData("valkey.internal")]
    [InlineData("localhost.example")]
    [InlineData("10.0.0.1")]
    public void IsLocal_RemoteHostName_ReturnsFalse(string host)
    {
        Assert.False(RespTransport.IsLocal(new DnsEndPoint(host, 6379)));
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("127.20.0.5")]
    [InlineData("::1")]
    public void IsLocal_LoopbackAddress_ReturnsTrue(string text)
    {
        Assert.True(RespTransport.IsLocal(new IPEndPoint(IPAddress.Parse(text), 6379)));
    }

    [Theory]
    [InlineData("10.0.0.1")]
    [InlineData("192.168.1.10")]
    [InlineData("2001:db8::1")]
    public void IsLocal_RemoteAddress_ReturnsFalse(string text)
    {
        Assert.False(RespTransport.IsLocal(new IPEndPoint(IPAddress.Parse(text), 6379)));
    }

    [Fact]
    public void IsLocal_UnixDomainSocket_ReturnsTrue()
    {
        Assert.True(RespTransport.IsLocal(new UnixDomainSocketEndPoint("/var/run/valkey.sock")));
    }

    [Fact]
    public void IsLocal_NullEndPoint_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => RespTransport.IsLocal(null!));
    }

    #endregion

    #region Check Tests

    [Theory]
    [InlineData("localhost:6379")]
    [InlineData("127.0.0.1:6379,127.0.0.2:6380")]
    [InlineData("valkey.internal:6379,ssl=true")]
    [InlineData("valkey.internal:6379,localhost:6380,ssl=true")]
    public void Check_EncryptedOrLocal_Passes(string configuration)
    {
        RespTransport.Check(configuration);
    }

    [Theory]
    [InlineData("valkey.internal:6379")]
    [InlineData("localhost:6379,valkey.internal:6380")]
    [InlineData("valkey.internal:6379,ssl=false")]
    public void Check_UnencryptedRemote_ThrowsUnsupported(string configuration)
    {
        var exception = Assert.Throws<CoordinationException>(() =>
            RespTransport.Check(configuration)
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(RespTransport.UnencryptedMessage, exception.Message);
    }

    [Fact]
    public void Check_NullConfiguration_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => RespTransport.Check(null!));
    }

    #endregion
}
