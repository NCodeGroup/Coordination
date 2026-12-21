// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Security.Authentication;

namespace NCode.Coordination.Consul.Server.Tests;

public sealed class ConsulTransportTests
{
    #region Create Tests

    [Fact]
    public void Create_Always_OwnsTheClient()
    {
        using var transport = ConsulTransport.Create();

        Assert.True(transport.OwnsClient);
    }

    [Fact]
    public void Create_Always_GivesTheClientNoTimeout()
    {
        using var transport = ConsulTransport.Create();

        Assert.Equal(Timeout.InfiniteTimeSpan, transport.Client.Timeout);
    }

    [Fact]
    public void Create_AHandler_DisposesItWithTheTransport()
    {
        var handler = new TrackedHandler();
        var transport = ConsulTransport.Create(handler);

        Assert.True(transport.OwnsClient);
        Assert.Equal(Timeout.InfiniteTimeSpan, transport.Client.Timeout);
        Assert.False(handler.IsDisposed);

        transport.Dispose();

        Assert.True(handler.IsDisposed);
    }

    [Fact]
    public void Create_NullHandler_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => ConsulTransport.Create(null!));

        Assert.Equal("handler", exception.ParamName);
    }

    #endregion

    #region CreateHandler Tests

    [Fact]
    public void CreateHandler_Always_AllowsOnlyTls12AndTls13()
    {
        using var handler = ConsulTransport.CreateHandler();

        Assert.Equal(
            SslProtocols.Tls12 | SslProtocols.Tls13,
            handler.SslOptions.EnabledSslProtocols
        );
    }

    [Fact]
    public void CreateHandler_Always_BoundsThePooledConnectionLifetime()
    {
        using var handler = ConsulTransport.CreateHandler();

        Assert.Equal(ConsulTransport.PooledConnectionLifetime, handler.PooledConnectionLifetime);
    }

    [Fact]
    public void CreateHandler_Always_FollowsNoRedirect()
    {
        using var handler = ConsulTransport.CreateHandler();

        Assert.False(handler.AllowAutoRedirect);
    }

    #endregion

    #region FromHostClient Tests

    [Fact]
    public void FromHostClient_Client_SendsThroughTheClient()
    {
        using var client = new HttpClient();
        using var transport = ConsulTransport.FromHostClient(client);

        Assert.Same(client, transport.Client);
    }

    [Fact]
    public void FromHostClient_Client_DoesNotOwnTheClient()
    {
        using var client = new HttpClient();
        using var transport = ConsulTransport.FromHostClient(client);

        Assert.False(transport.OwnsClient);
    }

    [Fact]
    public void FromHostClient_NullClient_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulTransport.FromHostClient(null!)
        );

        Assert.Equal("client", exception.ParamName);
    }

    #endregion

    #region Dispose Tests

    [Fact]
    public void Dispose_OwnedClient_DisposesTheClient()
    {
        var transport = ConsulTransport.Create();

        transport.Dispose();

        Assert.Throws<ObjectDisposedException>(() => transport.Client.CancelPendingRequests());
    }

    [Fact]
    public void Dispose_HostClient_LeavesTheClientWorking()
    {
        using var client = new HttpClient();
        var transport = ConsulTransport.FromHostClient(client);

        transport.Dispose();

        var exception = Record.Exception(client.CancelPendingRequests);
        Assert.Null(exception);
    }

    #endregion

    #region BlockingTimeout Tests

    [Fact]
    public void BlockingTimeout_Defaults_IsSixtyThreeAndAnEighthSeconds()
    {
        var address = new Uri("http://127.0.0.1:8500/");
        var settings = new ConsulSettings(address, "ncode/");
        var expected = TimeSpan.FromSeconds(63.125);

        Assert.Equal(expected, settings.BlockingTimeout);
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
