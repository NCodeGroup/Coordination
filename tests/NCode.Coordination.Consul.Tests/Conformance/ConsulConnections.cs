// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using NCode.Coordination.Consul.Server;

namespace NCode.Coordination.Consul.Tests.Conformance;

/// <summary>
/// Tracks the connections that one provider under test opens to Consul, so a test drops only its own provider's
/// connections: the handler it creates opens each socket itself and keeps it.
/// </summary>
internal sealed class ConsulConnections
{
    /// <summary>
    /// Creates a source whose task each new connection waits for before it opens, which holds them until it completes.
    /// </summary>
    /// <returns>The source, not completed.</returns>
    private static TaskCompletionSource CreateHeld() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Creates a source whose task is complete, so each new connection opens at once.
    /// </summary>
    /// <returns>The source, completed.</returns>
    private static TaskCompletionSource CreateOpen()
    {
        var opening = CreateHeld();
        opening.SetResult();

        return opening;
    }

    /// <summary>
    /// Gets a function that names the endpoint each new connection opens to in place of the one the handler asks for,
    /// such as a server's host port now, or null when each opens to the one the handler asks for.
    /// </summary>
    public Func<DnsEndPoint>? Route { get; init; }

    /// <summary>
    /// Gets the fault that <see cref="DropAsync"/> injects once it holds the new connections and drops the open ones,
    /// which takes these connections and releases them once it has taken its server down, or null for a drop alone.
    /// </summary>
    public Func<ConsulConnections, CancellationToken, ValueTask>? Fault { get; init; }

    /// <summary>
    /// Gets an action that each new connection calls as it reaches the hold, before it waits until <see cref="Hold"/>
    /// no longer holds it, or null for none, so that a test knows when a connection waits.
    /// </summary>
    public Action? Waiting { get; init; }

    /// <summary>
    /// Gets the count of the connections that the handler opened and that neither <see cref="Drop"/> nor the handler
    /// has closed.
    /// </summary>
    public int OpenCount => Opened.Count;

    /// <summary>
    /// Gets the sockets of the connections that the handler opened and that neither <see cref="Drop"/> nor the handler
    /// has closed.
    /// </summary>
    private ConcurrentDictionary<Socket, bool> Opened { get; } = new();

    /// <summary>
    /// Gets or sets the source whose task each new connection waits for before it opens, completed unless
    /// <see cref="Hold"/> holds the connections.
    /// </summary>
    private TaskCompletionSource Opening { get; set; } = CreateOpen();

    /// <summary>
    /// Creates the handler of the provider under test: the transport's own handler, whose connections open through
    /// this instance.
    /// </summary>
    /// <returns>The handler, which the transport that takes it disposes.</returns>
    public SocketsHttpHandler CreateHandler()
    {
        var handler = ConsulTransport.CreateHandler();
        handler.ConnectCallback = ConnectAsync;

        return handler;
    }

    /// <summary>
    /// Shuts down and disposes each tracked connection's socket, as a network that cuts it does.
    /// </summary>
    public void Drop()
    {
        foreach (var socket in Opened.Keys)
        {
            if (!Opened.TryRemove(socket, out _))
            {
                continue;
            }

            try
            {
                socket.Shutdown(SocketShutdown.Both);
            }
            catch (SocketException)
            {
                // The connection closed already.
            }
            catch (ObjectDisposedException)
            {
                // The connection closed already.
            }

            socket.Dispose();
        }
    }

    /// <summary>
    /// Makes each connection that the handler opens from now on wait until <see cref="Release"/>.
    /// </summary>
    public void Hold() => Opening = CreateHeld();

    /// <summary>
    /// Lets the connections that <see cref="Hold"/> holds open.
    /// </summary>
    public void Release() => Opening.TrySetResult();

    /// <summary>
    /// Drops the tracked connections and fails the test when none was open; given a <see cref="Fault"/>, holds the new
    /// connections, drops the open ones and injects the fault instead.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>A task that completes when the connections are dropped, or when the fault has ended.</returns>
    /// <exception cref="OperationCanceledException">The token is canceled.</exception>
    public ValueTask DropAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (Fault is { } fault)
        {
            // The kit's fault has begun once this returns its task, which comes before the fault takes the server.
            Hold();
            Drop();
            return fault(this, cancellationToken);
        }

        var open = OpenCount;
        Drop();
        Assert.True(open > 0, "The drop found no connection of the provider to close.");

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Opens a connection to the endpoint that <see cref="Route"/> names, or else to the one the handler asks for, once
    /// <see cref="Hold"/> no longer holds it, and tracks its socket.
    /// </summary>
    /// <param name="context">The context that names the endpoint.</param>
    /// <param name="cancellationToken">The token that cancels the connection.</param>
    /// <returns>The stream over the connected socket, which owns it and stops tracking it as it closes.</returns>
    private async ValueTask<Stream> ConnectAsync(
        SocketsHttpConnectionContext context,
        CancellationToken cancellationToken
    )
    {
        var opening = Opening.Task;
        Waiting?.Invoke();
        await opening.WaitAsync(cancellationToken);

        var endpoint = Route?.Invoke() ?? context.DnsEndPoint;
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(endpoint, cancellationToken);
        }
        catch
        {
            socket.Dispose();
            throw;
        }

        Opened[socket] = true;

        return new ConsulTrackedStream(socket, Opened);
    }
}
