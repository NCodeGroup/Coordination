// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace NCode.Coordination.Tests.Faults;

/// <summary>
/// Tracks the connections that one provider under test opens to its server, so a test drops only its own provider's
/// connections: each handler attached to it opens each socket through it, and it keeps the socket.
/// </summary>
// The Consul and etcd test projects compile this one source, so a fix to the drop or the hold reaches both.
internal class TrackedConnections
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
    /// Gets an action that each new connection calls as it reaches the hold, before it waits until <see cref="Hold"/>
    /// no longer holds it, or null for none, so that a test knows when a connection waits.
    /// </summary>
    public Action? Waiting { get; init; }

    /// <summary>
    /// Gets the count of the connections that a handler opened and that neither <see cref="Drop"/> nor the handler has
    /// closed.
    /// </summary>
    public int OpenCount => Opened.Count;

    /// <summary>
    /// Gets the sockets of the connections that a handler opened and that neither <see cref="Drop"/> nor the handler
    /// has closed.
    /// </summary>
    private ConcurrentDictionary<Socket, bool> Opened { get; } = new();

    /// <summary>
    /// Gets or sets the source whose task each new connection waits for before it opens, completed unless
    /// <see cref="Hold"/> holds the connections.
    /// </summary>
    private TaskCompletionSource Opening { get; set; } = CreateOpen();

    /// <summary>
    /// Makes a handler open each of its connections through this instance.
    /// </summary>
    /// <param name="handler">The handler of the provider under test.</param>
    /// <exception cref="ArgumentNullException">The handler is null.</exception>
    public void Attach(SocketsHttpHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);

        handler.ConnectCallback = ConnectAsync;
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

            closed++;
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

        return closed;
    }

    /// <summary>
    /// Makes each connection that a handler opens from now on wait until <see cref="Release"/>.
    /// </summary>
    public void Hold() => Opening = CreateHeld();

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
    public virtual ValueTask DropAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var closed = Drop();
        Assert.True(closed > 0, "The drop found no connection of the provider to close.");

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

        return new TrackedStream(socket, Opened);
    }
}
