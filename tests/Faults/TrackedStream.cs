// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Net.Sockets;

namespace NCode.Coordination.Tests.Faults;

/// <summary>
/// The stream over a connection that <see cref="TrackedConnections"/> opened, which owns its socket and stops tracking
/// it once the handler disposes the stream, as the handler does when the server closes the connection.
/// </summary>
/// <param name="socket">The connected socket.</param>
/// <param name="opened">The tracked sockets, from which the stream removes its own as it is disposed.</param>
// The Consul and etcd test projects compile this one source, so a fix to the tracking reaches both.
internal sealed class TrackedStream(Socket socket, ConcurrentDictionary<Socket, bool> opened)
    : NetworkStream(socket, ownsSocket: true)
{
    /// <summary>
    /// Gets the tracked sockets, from which the stream removes its own as it is disposed.
    /// </summary>
    private ConcurrentDictionary<Socket, bool> Opened { get; } = opened;

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            // A socket that a drop closed is tracked no longer, so the removal finds nothing to remove.
            _ = Opened.TryRemove(Socket, out _);
        }

        base.Dispose(disposing);
    }
}
