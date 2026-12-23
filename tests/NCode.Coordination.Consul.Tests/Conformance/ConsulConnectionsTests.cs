// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tests.Servers;
using Xunit.Sdk;
using static NCode.Coordination.Consul.Tests.Servers.ConsulTestScope;

namespace NCode.Coordination.Consul.Tests.Conformance;

public sealed class ConsulConnectionsTests(ConsulServers servers) : IDisposable
{
    private const string NoConnection = "The drop found no connection of the provider to close.";

    private const string Area = "connections";

    private static Uri Unreachable { get; } = new("http://127.0.0.1:1/");

    private static ReadOnlyMemory<byte> Value { get; } = "v"u8.ToArray();

    private static TimeSpan WaitLimit { get; } = TimeSpan.FromSeconds(60);

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private ConsulServer CreateServer(ConsulConnections connections, Uri address)
    {
        var settings = new ConsulSettings(address, KeyPrefix) { Token = ConsulCluster.Token };
        var handler = connections.CreateHandler();
        var transport = ConsulTransport.Create(handler);
        Scope.Own(transport);

        return new ConsulServer(transport, settings);
    }

    private ConsulServer CreateSingleServer(ConsulConnections connections, string release)
    {
        var single = servers.Single(release);

        return CreateServer(connections, single.Address);
    }

    #region Drop Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task Drop_AfterARequest_LeavesNoConnectionOpen(string release)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var connections = new ConsulConnections();
        var server = CreateSingleServer(connections, release);
        var key = NewKey(Area);
        _ = await server.PutAsync(key, Value, cancellationToken);

        connections.Drop();

        Assert.Equal(0, connections.OpenCount);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task Drop_BeforeARequest_LetsTheRequestAnswerOverANewConnection(string release)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var connections = new ConsulConnections();
        var server = CreateSingleServer(connections, release);
        var key = NewKey(Area);
        _ = await server.PutAsync(key, Value, cancellationToken);
        connections.Drop();

        var answered = await server.PutAsync(key, Value, cancellationToken);

        Assert.True(answered);
        Assert.Equal(1, connections.OpenCount);
    }

    #endregion

    #region Hold Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task Hold_BeforeARequest_KeepsItsConnectionShutUntilRelease(string release)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var single = servers.Single(release);
        var address = single.Address;
        var endpoint = new DnsEndPoint(address.Host, address.Port);
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var released = false;
        var openedWhileHeld = false;
        var connections = new ConsulConnections
        {
            Waiting = () => waiting.TrySetResult(),
            Route = () =>
            {
                openedWhileHeld = !Volatile.Read(ref released);
                return endpoint;
            },
        };
        var server = CreateServer(connections, address);
        var key = NewKey(Area);
        connections.Hold();

        var putting = server.PutAsync(key, Value, cancellationToken).AsTask();
        await waiting.Task.WaitAsync(WaitLimit, cancellationToken);
        var answeredWhileHeld = putting.IsCompleted;
        var trackedWhileHeld = connections.OpenCount;
        Volatile.Write(ref released, true);
        connections.Release();
        var answered = await putting;

        Assert.False(answeredWhileHeld);
        Assert.Equal(0, trackedWhileHeld);
        Assert.False(openedWhileHeld);
        Assert.True(answered);
    }

    #endregion

    #region DropAsync Tests

    [Fact]
    public async Task DropAsync_BeforeAnyConnection_FailsTheTest()
    {
        var connections = new ConsulConnections();

        var exception = await Assert.ThrowsAsync<TrueException>(() =>
            connections.DropAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.StartsWith(NoConnection, exception.Message);
    }

    [Fact]
    public async Task DropAsync_WhenTheTokenIsCanceled_ThrowsOperationCanceledException()
    {
        using var source = new CancellationTokenSource();
        await source.CancelAsync();
        var canceledToken = source.Token;
        var connections = new ConsulConnections();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            connections.DropAsync(canceledToken).AsTask()
        );
    }

    [Fact]
    public async Task DropAsync_WithAFault_HandsTheFaultTheseConnections()
    {
        ConsulConnections? handed = null;
        var connections = new ConsulConnections
        {
            Fault = (held, _) =>
            {
                handed = held;
                return ValueTask.CompletedTask;
            },
        };

        await connections.DropAsync(TestContext.Current.CancellationToken);

        Assert.Same(connections, handed);
    }

    [Fact]
    public async Task DropAsync_WithAFaultAndNoConnection_DoesNotFailTheTest()
    {
        var connections = new ConsulConnections { Fault = (_, _) => ValueTask.CompletedTask };

        var exception = await Record.ExceptionAsync(() =>
            connections.DropAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Null(exception);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task DropAsync_WithAFault_LeavesNoConnectionOpenWhenTheFaultRuns(string release)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var openAtTheFault = -1;
        var connections = new ConsulConnections
        {
            Fault = (held, _) =>
            {
                openAtTheFault = held.OpenCount;
                return ValueTask.CompletedTask;
            },
        };
        var server = CreateSingleServer(connections, release);
        var key = NewKey(Area);
        _ = await server.PutAsync(key, Value, cancellationToken);

        await connections.DropAsync(cancellationToken);

        Assert.Equal(0, openAtTheFault);
    }

    #endregion

    #region OpenCount Property Tests

    [Fact]
    public void OpenCount_BeforeAnyConnection_IsZero()
    {
        var connections = new ConsulConnections();

        var open = connections.OpenCount;

        Assert.Equal(0, open);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task OpenCount_AfterARequest_CountsItsOneConnection(string release)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var connections = new ConsulConnections();
        var server = CreateSingleServer(connections, release);
        var key = NewKey(Area);
        _ = await server.PutAsync(key, Value, cancellationToken);

        var open = connections.OpenCount;

        Assert.Equal(1, open);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task OpenCount_AfterTheHandlerClosesItsConnection_CountsNone(string release)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var connections = new ConsulConnections();
        var single = servers.Single(release);
        var settings = new ConsulSettings(single.Address, KeyPrefix)
        {
            Token = ConsulCluster.Token,
        };
        var handler = connections.CreateHandler();
        var transport = ConsulTransport.Create(handler);
        Scope.Own(transport);
        var server = new ConsulServer(transport, settings);
        var key = NewKey(Area);
        _ = await server.PutAsync(key, Value, cancellationToken);

        transport.Dispose();

        Assert.Equal(0, connections.OpenCount);
    }

    #endregion

    #region Route Property Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task Route_WhenSet_OpensEachConnectionToTheEndpointItNames(string release)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var single = servers.Single(release);
        var address = single.Address;
        var endpoint = new DnsEndPoint(address.Host, address.Port);
        var connections = new ConsulConnections { Route = () => endpoint };
        var server = CreateServer(connections, Unreachable);
        var key = NewKey(Area);

        var answered = await server.PutAsync(key, Value, cancellationToken);

        Assert.True(answered);
    }

    #endregion
}
