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

    [Fact]
    public void Create_AHandler_DisposesItWithTheTransport()
    {
        var handler = new TrackedHandler();
        var transport = EtcdTransport.Create(handler);

        Assert.True(transport.OwnsClient);
        Assert.Equal(Timeout.InfiniteTimeSpan, transport.Client.Timeout);
        Assert.False(handler.IsDisposed);

        transport.Dispose();

        Assert.True(handler.IsDisposed);
    }

    [Fact]
    public void Create_NullHandler_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => EtcdTransport.Create(null!));

        Assert.Equal("handler", exception.ParamName);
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

    private sealed class TrackedHandler : HttpMessageHandler
    {
        public bool IsDisposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();
    }
}
