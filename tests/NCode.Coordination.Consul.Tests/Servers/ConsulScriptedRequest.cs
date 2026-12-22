// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Tests.Servers;

/// <summary>
/// A request that a scripted Consul received.
/// </summary>
/// <param name="Method">The method of the request.</param>
/// <param name="Target">The path and the query of the request.</param>
/// <param name="Body">The body of the request, empty for none.</param>
internal sealed record ConsulScriptedRequest(HttpMethod Method, string Target, string Body)
{
    /// <summary>
    /// Reads the operations of a transaction from the body of the request that sent it.
    /// </summary>
    /// <param name="body">The body of the request.</param>
    /// <returns>The operations, in the order the request sent them.</returns>
    /// <exception cref="InvalidOperationException">The body holds no operations.</exception>
    public static ConsulTxnOperation[] OperationsOf(string body)
    {
        var info = ConsulJsonContext.Default.ConsulTxnOperationArray;
        var operations = JsonSerializer.Deserialize(body, info);

        return operations
            ?? throw new InvalidOperationException("The request holds no operations.");
    }
}
