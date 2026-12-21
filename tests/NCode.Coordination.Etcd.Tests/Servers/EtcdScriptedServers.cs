// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Server;
using static NCode.Coordination.Etcd.Tests.Servers.EtcdTestScope;

namespace NCode.Coordination.Etcd.Tests.Servers;

/// <summary>
/// Creates seams to etcd whose answers a test scripts, for the failures that a real server never gives.
/// </summary>
internal static class EtcdScriptedServers
{
    private static Uri Endpoint { get; } = new("http://127.0.0.1:2379/");

    /// <summary>
    /// Creates a seam to etcd that answers each request with the next body, as etcd answers with 200.
    /// </summary>
    /// <param name="scope">The scope that disposes the seam with the test.</param>
    /// <param name="answers">The JSON bodies to answer with, in the order of the requests.</param>
    /// <returns>The seam.</returns>
    public static EtcdServer Create(EtcdTestScope scope, params IEnumerable<string> answers)
    {
        var handler = new EtcdScriptedHandler(answers);

        return Create(scope, handler);
    }

    /// <summary>
    /// Creates a seam to etcd over a handler the test holds, so the test can read the requests it received.
    /// </summary>
    /// <param name="scope">The scope that disposes the seam with the test.</param>
    /// <param name="handler">The handler that answers and records the requests.</param>
    /// <returns>The seam.</returns>
    public static EtcdServer Create(EtcdTestScope scope, EtcdScriptedHandler handler)
    {
        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var transport = EtcdTransport.FromHostClient(client);
        var settings = new EtcdSettings([Endpoint], KeyPrefix);
        var server = new EtcdServer(transport, settings, null);
        scope.Own(server);
        scope.Own(transport);
        scope.Own(client);

        return server;
    }
}
