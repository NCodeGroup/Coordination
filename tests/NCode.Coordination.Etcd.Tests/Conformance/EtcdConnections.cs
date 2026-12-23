// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Server;

namespace NCode.Coordination.Etcd.Tests.Conformance;

/// <summary>
/// Tracks the connections that one provider under test opens to etcd, so a test drops only its own provider's
/// connections.
/// </summary>
internal sealed class EtcdConnections : TrackedConnections
{
    /// <summary>
    /// Creates the handler of the provider under test: the transport's own handler, whose connections open through
    /// this instance.
    /// </summary>
    /// <returns>The handler, which the transport that takes it disposes.</returns>
    public SocketsHttpHandler CreateHandler()
    {
        var handler = EtcdTransport.CreateHandler();
        Attach(handler);

        return handler;
    }
}
