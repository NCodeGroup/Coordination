// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdEndpointsTests
{
    #region Check Tests

    [Fact]
    public void Check_NullEndpoint_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            EtcdEndpoints.Check(null!, "endpoint")
        );

        Assert.Equal("endpoint", exception.ParamName);
    }

    [Fact]
    public void Check_UpperCaseUri_ReturnsLowerCaseWithSlash()
    {
        var endpoint = new Uri("HTTPS://Etcd:2379");

        var result = EtcdEndpoints.Check(endpoint, "endpoint");

        Assert.Equal("https://etcd:2379/", result.OriginalString);
    }

    [Theory]
    [InlineData("ftp://etcd:2379/")]
    [InlineData("https://user@etcd:2379/")]
    [InlineData("https://etcd:2379/v3")]
    [InlineData("https://etcd:2379/?a=b")]
    [InlineData("https://etcd:2379/#a")]
    public void Check_InvalidEndpoint_ThrowsWithMessageAndParameter(string text)
    {
        var endpoint = new Uri(text);

        var exception = Assert.Throws<ArgumentException>(() =>
            EtcdEndpoints.Check(endpoint, "endpoint")
        );

        Assert.Equal("endpoint", exception.ParamName);
        Assert.StartsWith(
            EtcdEndpoints.EndpointMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Check_RelativeUri_ThrowsWithMessageAndParameter()
    {
        var endpoint = new Uri("etcd-0/v3", UriKind.Relative);

        var exception = Assert.Throws<ArgumentException>(() =>
            EtcdEndpoints.Check(endpoint, "endpoint")
        );

        Assert.Equal("endpoint", exception.ParamName);
        Assert.StartsWith(
            EtcdEndpoints.EndpointMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    #endregion

    #region IsLocal Tests

    [Theory]
    [InlineData("http://localhost:2379/")]
    [InlineData("http://LocalHost:2379/")]
    [InlineData("http://127.10.0.2:2379/")]
    [InlineData("http://127.1.2.3:2379/")]
    [InlineData("http://[::1]:2379/")]
    [InlineData("http://0x7f000001:2379/")]
    [InlineData("http://loopback:2379/")]
    public void IsLocal_LocalHost_ReturnsTrue(string text)
    {
        var endpoint = new Uri(text);

        var isLocal = EtcdEndpoints.IsLocal(endpoint);

        Assert.True(isLocal);
    }

    [Theory]
    [InlineData("http://etcd:2379/")]
    [InlineData("http://10.0.0.1:2379/")]
    [InlineData("http://128.0.0.1:2379/")]
    [InlineData("http://[::2]:2379/")]
    [InlineData("http://localhost.:2379/")]
    [InlineData("http://localhost.example:2379/")]
    public void IsLocal_RemoteHost_ReturnsFalse(string text)
    {
        var endpoint = new Uri(text);

        var isLocal = EtcdEndpoints.IsLocal(endpoint);

        Assert.False(isLocal);
    }

    [Fact]
    public void IsLocal_NullEndpoint_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => EtcdEndpoints.IsLocal(null!));

        Assert.Equal("endpoint", exception.ParamName);
    }

    #endregion

    #region IsAllowed Tests

    [Fact]
    public void IsAllowed_TwoHttpsEndpoints_ReturnsTrue()
    {
        var endpoints = new[] { new Uri("https://etcd-0:2379/"), new Uri("https://etcd-1:2379/") };

        var isAllowed = EtcdEndpoints.IsAllowed(endpoints, false);

        Assert.True(isAllowed);
    }

    [Fact]
    public void IsAllowed_LoopbackHttp_ReturnsTrue()
    {
        var endpoints = new[] { new Uri("http://127.0.0.1:2379/") };

        var isAllowed = EtcdEndpoints.IsAllowed(endpoints, false);

        Assert.True(isAllowed);
    }

    [Fact]
    public void IsAllowed_RemoteHttpWhenAllowed_ReturnsTrue()
    {
        var endpoints = new[] { new Uri("http://etcd-0:2379/") };

        var isAllowed = EtcdEndpoints.IsAllowed(endpoints, true);

        Assert.True(isAllowed);
    }

    [Fact]
    public void IsAllowed_HttpsBesideRemoteHttp_ReturnsFalse()
    {
        var endpoints = new[] { new Uri("https://etcd-0:2379/"), new Uri("http://etcd-1:2379/") };

        var isAllowed = EtcdEndpoints.IsAllowed(endpoints, false);

        Assert.False(isAllowed);
    }

    [Fact]
    public void IsAllowed_NullEndpoints_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            EtcdEndpoints.IsAllowed(null!, false)
        );

        Assert.Equal("endpoints", exception.ParamName);
    }

    #endregion
}
