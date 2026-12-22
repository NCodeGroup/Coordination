// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Net.Sockets;
using NCode.Coordination.Etcd.Server;

namespace NCode.Coordination.Etcd.Tests.Conformance;

/// <summary>
/// Tracks the connections that one provider under test opens to etcd, so a test drops only its own provider's
/// connections: the handler it creates opens each socket itself and keeps it.
/// </summary>
internal sealed class EtcdConnections
{
    /// <summary>
    /// Creates the source whose task each new connection waits for before it opens.
    /// </summary>
    /// <param name="open">Whether the connections open at once.</param>
    /// <returns>The source, completed when the connections open at once.</returns>
    private static TaskCompletionSource CreateOpening(bool open)
    {
        var opening = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (open)
        {
            opening.SetResult();
        }

        return opening;
    }

    /// <summary>
    /// Gets the sockets of the connections that the handler opened and <see cref="Drop"/> hasn't closed.
    /// </summary>
    private ConcurrentDictionary<Socket, bool> Opened { get; } = new();

    /// <summary>
    /// Gets or sets the source whose task each new connection waits for before it opens, completed unless
    /// <see cref="Hold"/> holds the connections.
    /// </summary>
    private TaskCompletionSource Opening { get; set; } = CreateOpening(true);

    /// <summary>
    /// Creates the handler of the provider under test: the transport's own handler, whose connections open through
    /// this instance.
    /// </summary>
    /// <returns>The handler, which the transport that takes it disposes.</returns>
    public SocketsHttpHandler CreateHandler()
    {
        var handler = EtcdTransport.CreateHandler();
        handler.ConnectCallback = ConnectAsync;

        return handler;
    }

    /// <summary>
    /// Shuts down and disposes each tracked connection's socket, as a network that cuts it does.
    /// </summary>
    /// <returns>The count of the connections that were open.</returns>
    public int Drop()
    {
        var closed = 0;
        foreach (var socket in Opened.Keys)
        {
            if (!Opened.TryRemove(socket, out _))
            {
                continue;
            }

            try
            {
                socket.Shutdown(SocketShutdown.Both);
                closed++;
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

        return closed;
    }

    /// <summary>
    /// Makes each connection that the handler opens from now on wait until <see cref="Release"/>.
    /// </summary>
    public void Hold() => Opening = CreateOpening(false);

    /// <summary>
    /// Lets the connections that <see cref="Hold"/> holds open.
    /// </summary>
    public void Release() => Opening.TrySetResult();

    /// <summary>
    /// Drops the tracked connections and fails the test when none was open.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>A task that completes when the connections are dropped.</returns>
    /// <exception cref="OperationCanceledException">The token is canceled.</exception>
    public ValueTask DropAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var closed = Drop();
        Assert.True(closed > 0, "The drop found no connection of the provider to close.");

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Opens a connection to the endpoint the handler asks for, once <see cref="Hold"/> no longer holds it, and tracks
    /// its socket.
    /// </summary>
    /// <param name="context">The context that names the endpoint.</param>
    /// <param name="cancellationToken">The token that cancels the connection.</param>
    /// <returns>The stream over the connected socket, which owns the socket.</returns>
    private async ValueTask<Stream> ConnectAsync(
        SocketsHttpConnectionContext context,
        CancellationToken cancellationToken
    )
    {
        var opening = Opening.Task;
        await opening.WaitAsync(cancellationToken);

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(context.DnsEndPoint, cancellationToken);
        }
        catch
        {
            socket.Dispose();
            throw;
        }

        Opened[socket] = true;

        return new NetworkStream(socket, ownsSocket: true);
    }
}
