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

    /// <summary>
    /// Reads the key-value operation of each operation of the transaction that the request sent.
    /// </summary>
    /// <returns>The key-value operations, in the order the request sent them.</returns>
    /// <exception cref="InvalidOperationException">
    /// The body holds no operations, or an operation holds no key-value operation.
    /// </exception>
    public ConsulTxnKv[] KvOperations()
    {
        var operations = OperationsOf(Body);
        var kvs = new ConsulTxnKv[operations.Length];
        for (var position = 0; position < kvs.Length; position++)
        {
            kvs[position] = operations[position].Kv
                ?? throw new InvalidOperationException("The operation holds no key-value.");
        }

        return kvs;
    }
}
