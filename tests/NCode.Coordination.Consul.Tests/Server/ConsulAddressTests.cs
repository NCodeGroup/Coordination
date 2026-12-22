// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Server.Tests;

public sealed class ConsulAddressTests
{
    #region Check Tests

    [Fact]
    public void Check_NullAddress_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulAddress.Check(null!, "address")
        );

        Assert.Equal("address", exception.ParamName);
    }

    [Fact]
    public void Check_UpperCaseUri_ReturnsLowerCaseWithSlash()
    {
        var address = new Uri("HTTPS://Consul:8501");

        var result = ConsulAddress.Check(address, "address");

        Assert.Equal("https://consul:8501/", result.OriginalString);
    }

    [Theory]
    [InlineData("ftp://consul:8501/")]
    [InlineData("https://user@consul:8501/")]
    [InlineData("https://consul:8501/v1")]
    [InlineData("https://consul:8501/?a=b")]
    [InlineData("https://consul:8501/#a")]
    public void Check_InvalidAddress_ThrowsWithMessageAndParameter(string text)
    {
        var address = new Uri(text);

        var exception = Assert.Throws<ArgumentException>(() =>
            ConsulAddress.Check(address, "address")
        );

        Assert.Equal("address", exception.ParamName);
        Assert.StartsWith(
            ConsulAddress.AddressMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Check_RelativeUri_ThrowsWithMessageAndParameter()
    {
        var address = new Uri("consul-0/v1", UriKind.Relative);

        var exception = Assert.Throws<ArgumentException>(() =>
            ConsulAddress.Check(address, "address")
        );

        Assert.Equal("address", exception.ParamName);
        Assert.StartsWith(
            ConsulAddress.AddressMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    #endregion

    #region IsLocal Tests

    [Theory]
    [InlineData("http://localhost:8500/")]
    [InlineData("http://LocalHost:8500/")]
    [InlineData("http://127.10.0.2:8500/")]
    [InlineData("http://127.1.2.3:8500/")]
    [InlineData("http://[::1]:8500/")]
    [InlineData("http://[::ffff:127.0.0.1]:8500/")]
    [InlineData("http://0x7f000001:8500/")]
    [InlineData("http://loopback:8500/")]
    public void IsLocal_LocalHost_ReturnsTrue(string text)
    {
        var address = new Uri(text);

        var isLocal = ConsulAddress.IsLocal(address);

        Assert.True(isLocal);
    }

    [Theory]
    [InlineData("http://consul:8500/")]
    [InlineData("http://10.0.0.1:8500/")]
    [InlineData("http://128.0.0.1:8500/")]
    [InlineData("http://[::2]:8500/")]
    [InlineData("http://[::ffff:10.0.0.1]:8500/")]
    [InlineData("http://localhost.:8500/")]
    [InlineData("http://localhost.example:8500/")]
    public void IsLocal_RemoteHost_ReturnsFalse(string text)
    {
        var address = new Uri(text);

        var isLocal = ConsulAddress.IsLocal(address);

        Assert.False(isLocal);
    }

    [Fact]
    public void IsLocal_NullAddress_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => ConsulAddress.IsLocal(null!));

        Assert.Equal("address", exception.ParamName);
    }

    #endregion

    #region IsAllowed Tests

    [Fact]
    public void IsAllowed_Https_ReturnsTrue()
    {
        var address = new Uri("https://consul-0:8501/");

        var isAllowed = ConsulAddress.IsAllowed(address, false);

        Assert.True(isAllowed);
    }

    [Fact]
    public void IsAllowed_LoopbackHttp_ReturnsTrue()
    {
        var address = new Uri("http://127.0.0.1:8500/");

        var isAllowed = ConsulAddress.IsAllowed(address, false);

        Assert.True(isAllowed);
    }

    [Fact]
    public void IsAllowed_RemoteHttpWhenAllowed_ReturnsTrue()
    {
        var address = new Uri("http://consul-0:8500/");

        var isAllowed = ConsulAddress.IsAllowed(address, true);

        Assert.True(isAllowed);
    }

    [Fact]
    public void IsAllowed_RemoteHttp_ReturnsFalse()
    {
        var address = new Uri("http://consul-0:8500/");

        var isAllowed = ConsulAddress.IsAllowed(address, false);

        Assert.False(isAllowed);
    }

    [Fact]
    public void IsAllowed_NullAddress_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulAddress.IsAllowed(null!, false)
        );

        Assert.Equal("address", exception.ParamName);
    }

    #endregion
}
