// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Server;

namespace NCode.Coordination.Consul.Tests.Conformance;

/// <summary>
/// Tracks the connections that one provider under test opens to Consul, so a test drops only its own provider's
/// connections, and injects a fault of a cluster of its own in place of a drop alone when it holds one.
/// </summary>
internal sealed class ConsulConnections : TrackedConnections
{
    /// <summary>
    /// Gets the fault that <see cref="DropAsync"/> injects once it holds the new connections and drops the open ones,
    /// which takes these connections and releases them once it has taken its server down, or null for a drop alone.
    /// </summary>
    public Func<ConsulConnections, CancellationToken, ValueTask>? Fault { get; init; }

    /// <summary>
    /// Creates the handler of the provider under test: the transport's own handler, whose connections open through
    /// this instance.
    /// </summary>
    /// <returns>The handler, which the transport that takes it disposes.</returns>
    public SocketsHttpHandler CreateHandler()
    {
        var handler = ConsulTransport.CreateHandler();
        Attach(handler);

        return handler;
    }

    /// <summary>
    /// Drops the tracked connections and fails the test when none was open; given a <see cref="Fault"/>, holds the new
    /// connections, drops the open ones and injects the fault instead.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>A task that completes when the connections are dropped, or when the fault has ended.</returns>
    /// <exception cref="OperationCanceledException">The token is canceled.</exception>
    public override ValueTask DropAsync(CancellationToken cancellationToken)
    {
        if (Fault is not { } fault)
        {
            return base.DropAsync(cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();

        // The kit's fault has begun once this returns its task, which comes before the fault takes the server.
        Hold();
        // Closes the open connections: unlike a drop alone, which fails when none was open, the fault needs no count.
        _ = Drop();
        return fault(this, cancellationToken);
    }
}
