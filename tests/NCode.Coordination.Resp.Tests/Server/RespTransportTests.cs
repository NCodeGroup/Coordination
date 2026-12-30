// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Sockets;

namespace NCode.Coordination.Resp.Server.Tests;

public sealed class RespTransportTests
{
    private const int Port = 6379;

    #region IsLocal Tests

    [Theory]
    [InlineData("localhost")]
    [InlineData("LOCALHOST")]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public void IsLocal_LocalHostName_ReturnsTrue(string host)
    {
        var endPoint = new DnsEndPoint(host, Port);

        var result = RespTransport.IsLocal(endPoint);

        Assert.True(result);
    }

    [Theory]
    [InlineData("valkey.internal")]
    [InlineData("localhost.example")]
    [InlineData("10.0.0.1")]
    public void IsLocal_RemoteHostName_ReturnsFalse(string host)
    {
        var endPoint = new DnsEndPoint(host, Port);

        var result = RespTransport.IsLocal(endPoint);

        Assert.False(result);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("127.20.0.5")]
    [InlineData("::1")]
    public void IsLocal_LoopbackAddress_ReturnsTrue(string text)
    {
        var address = IPAddress.Parse(text);
        var endPoint = new IPEndPoint(address, Port);

        var result = RespTransport.IsLocal(endPoint);

        Assert.True(result);
    }

    [Theory]
    [InlineData("10.0.0.1")]
    [InlineData("192.168.1.10")]
    [InlineData("2001:db8::1")]
    public void IsLocal_RemoteAddress_ReturnsFalse(string text)
    {
        var address = IPAddress.Parse(text);
        var endPoint = new IPEndPoint(address, Port);

        var result = RespTransport.IsLocal(endPoint);

        Assert.False(result);
    }

    [Fact]
    public void IsLocal_UnixDomainSocket_ReturnsTrue()
    {
        var endPoint = new UnixDomainSocketEndPoint("/var/run/valkey.sock");

        var result = RespTransport.IsLocal(endPoint);

        Assert.True(result);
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
        RespTransport.Check(configuration, allowUnencrypted: false);
    }

    [Theory]
    [InlineData("valkey.internal:6379")]
    [InlineData("localhost:6379,valkey.internal:6380")]
    [InlineData("valkey.internal:6379,ssl=false")]
    public void Check_UnencryptedRemote_ThrowsUnsupported(string configuration)
    {
        var exception = Assert.Throws<CoordinationException>(() =>
            RespTransport.Check(configuration, allowUnencrypted: false)
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(RespTransport.UnencryptedMessage, exception.Message);
    }

    [Theory]
    [InlineData("valkey.internal:6379")]
    [InlineData("localhost:6379,valkey.internal:6380")]
    [InlineData("valkey.internal:6379,ssl=false")]
    public void Check_UnencryptedRemoteAllowed_Passes(string configuration)
    {
        RespTransport.Check(configuration, allowUnencrypted: true);
    }

    [Theory]
    [InlineData("127.0.0.1:26379,127.0.0.1:26380,serviceName=coordination")]
    [InlineData("localhost:26379,serviceName=coordination")]
    public void Check_LocalSentinels_Passes(string configuration)
    {
        RespTransport.Check(configuration, allowUnencrypted: false);
    }

    [Theory]
    [InlineData("sentinel.internal:26379,serviceName=coordination,ssl=true")]
    [InlineData("localhost:26379,sentinel.internal:26380,serviceName=coordination,ssl=true")]
    public void Check_EncryptedRemoteSentinels_Passes(string configuration)
    {
        RespTransport.Check(configuration, allowUnencrypted: false);
    }

    [Theory]
    [InlineData("sentinel.internal:26379,serviceName=coordination")]
    [InlineData("localhost:26379,sentinel.internal:26380,serviceName=coordination")]
    public void Check_UnencryptedRemoteSentinels_ThrowsUnsupported(string configuration)
    {
        var exception = Assert.Throws<CoordinationException>(() =>
            RespTransport.Check(configuration, allowUnencrypted: false)
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(RespTransport.UnencryptedMessage, exception.Message);
    }

    [Fact]
    public void Check_NullConfiguration_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
            RespTransport.Check(null!, allowUnencrypted: false)
        );
    }

    #endregion
}
