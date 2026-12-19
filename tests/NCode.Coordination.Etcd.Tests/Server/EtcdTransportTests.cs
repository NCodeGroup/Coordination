// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdTransportTests
{
    #region Create Tests

    [Fact]
    public void Create_Always_OwnsAClientWithInfiniteTimeout()
    {
        using var transport = EtcdTransport.Create();

        Assert.True(transport.OwnsClient);
        Assert.Equal(Timeout.InfiniteTimeSpan, transport.Client.Timeout);
    }

    #endregion

    #region FromHostClient Tests

    [Fact]
    public void FromHostClient_Client_KeepsTheClientUnowned()
    {
        using var client = new HttpClient();
        using var transport = EtcdTransport.FromHostClient(client);

        Assert.Same(client, transport.Client);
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

        client.CancelPendingRequests();
    }

    #endregion
}
