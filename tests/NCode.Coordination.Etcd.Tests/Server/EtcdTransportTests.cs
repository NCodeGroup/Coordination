// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Security.Authentication;

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdTransportTests
{
    #region Create Tests

    [Fact]
    public void Create_Always_OwnsTheClient()
    {
        using var transport = EtcdTransport.Create();

        Assert.True(transport.OwnsClient);
    }

    [Fact]
    public void Create_Always_GivesTheClientNoTimeout()
    {
        using var transport = EtcdTransport.Create();

        Assert.Equal(Timeout.InfiniteTimeSpan, transport.Client.Timeout);
    }

    #endregion

    #region CreateHandler Tests

    [Fact]
    public void CreateHandler_Always_AllowsOnlyTls12AndTls13()
    {
        using var handler = EtcdTransport.CreateHandler();

        Assert.Equal(
            SslProtocols.Tls12 | SslProtocols.Tls13,
            handler.SslOptions.EnabledSslProtocols
        );
    }

    [Fact]
    public void CreateHandler_Always_BoundsThePooledConnectionLifetime()
    {
        using var handler = EtcdTransport.CreateHandler();

        Assert.Equal(EtcdTransport.PooledConnectionLifetime, handler.PooledConnectionLifetime);
    }

    [Fact]
    public void CreateHandler_Always_FollowsNoRedirect()
    {
        using var handler = EtcdTransport.CreateHandler();

        Assert.False(handler.AllowAutoRedirect);
    }

    #endregion

    #region FromHostClient Tests

    [Fact]
    public void FromHostClient_Client_SendsThroughTheClient()
    {
        using var client = new HttpClient();
        using var transport = EtcdTransport.FromHostClient(client);

        Assert.Same(client, transport.Client);
    }

    [Fact]
    public void FromHostClient_Client_DoesNotOwnTheClient()
    {
        using var client = new HttpClient();
        using var transport = EtcdTransport.FromHostClient(client);

        Assert.False(transport.OwnsClient);
    }

    [Fact]
    public void FromHostClient_NullClient_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            EtcdTransport.FromHostClient(null!)
        );

        Assert.Equal("client", exception.ParamName);
    }

    #endregion

    #region Dispose Tests

    [Fact]
    public void Dispose_OwnedClient_DisposesTheClient()
    {
        var transport = EtcdTransport.Create();

        transport.Dispose();

        Assert.Throws<ObjectDisposedException>(() => transport.Client.CancelPendingRequests());
    }

    [Fact]
    public void Dispose_HostClient_LeavesTheClientWorking()
    {
        using var client = new HttpClient();
        var transport = EtcdTransport.FromHostClient(client);

        transport.Dispose();

        var exception = Record.Exception(client.CancelPendingRequests);
        Assert.Null(exception);
    }

    #endregion
}
