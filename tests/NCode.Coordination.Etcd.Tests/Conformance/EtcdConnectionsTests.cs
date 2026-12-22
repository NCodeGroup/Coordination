// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Wire;
using Xunit.Sdk;
using static NCode.Coordination.Etcd.Tests.Servers.EtcdTestScope;

namespace NCode.Coordination.Etcd.Tests.Conformance;

public sealed class EtcdConnectionsTests(EtcdServers servers) : IDisposable
{
    private EtcdTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    #region Drop Tests

    [Fact]
    public void Drop_BeforeAnyConnection_ClosesNone()
    {
        var connections = new EtcdConnections();

        var closed = connections.Drop();

        Assert.Equal(0, closed);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task Drop_AfterARequest_ClosesItsConnectionAndTheNextRequestOpensAnother(
        string release
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var connections = new EtcdConnections();
        var single = servers.Single(release);
        var settings = new EtcdSettings(single.Endpoints, KeyPrefix);
        var handler = connections.CreateHandler();
        var transport = EtcdTransport.Create(handler);
        var server = new EtcdServer(transport, settings, User);
        Scope.Own(server);
        Scope.Own(transport);
        var put = new EtcdPutRequest { Key = NewKey("drop"), Value = [1] };
        await server.PutAsync(put, cancellationToken);

        var first = connections.Drop();
        var response = await server.PutAsync(put, cancellationToken);
        var second = connections.Drop();

        Assert.True(first > 0);
        Assert.NotNull(response.Header);
        Assert.True(second > 0);
    }

    #endregion

    #region Hold Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task Hold_BeforeARequest_KeepsItsConnectionShutUntilRelease(string release)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var connections = new EtcdConnections();
        var single = servers.Single(release);
        var settings = new EtcdSettings(single.Endpoints, KeyPrefix);
        var handler = connections.CreateHandler();
        var transport = EtcdTransport.Create(handler);
        var server = new EtcdServer(transport, settings, User);
        Scope.Own(server);
        Scope.Own(transport);
        var put = new EtcdPutRequest { Key = NewKey("hold"), Value = [1] };
        await server.PutAsync(put, cancellationToken);

        connections.Hold();
        var dropped = connections.Drop();
        var putting = server.PutAsync(put, cancellationToken).AsTask();
        var whileHeld = connections.Drop();
        var completedWhileHeld = putting.IsCompleted;
        connections.Release();
        var response = await putting;

        Assert.True(dropped > 0);
        Assert.Equal(0, whileHeld);
        Assert.False(completedWhileHeld);
        Assert.NotNull(response.Header);
    }

    #endregion

    #region DropAsync Tests

    [Fact]
    public async Task DropAsync_BeforeAnyConnection_FailsTheTest()
    {
        const string noConnection = "The drop found no connection of the provider to close.";
        var connections = new EtcdConnections();

        var exception = await Assert.ThrowsAsync<TrueException>(() =>
            connections.DropAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Contains(noConnection, exception.Message);
    }

    #endregion
}
