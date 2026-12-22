// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Net;
using System.Text.Json;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Tests.Servers;

/// <summary>
/// One answer of a scripted Consul: a status and a body.
/// </summary>
/// <param name="Status">The status of the answer.</param>
/// <param name="Body">The body of the answer, empty for none.</param>
internal sealed record ConsulScriptedAnswer(HttpStatusCode Status, string Body)
{
    /// <summary>
    /// The body of a transaction that Consul applied.
    /// </summary>
    public const string AppliedBody = """{"Results":null,"Errors":null}""";

    /// <summary>
    /// Gets the answer to a transaction that Consul applied.
    /// </summary>
    public static ConsulScriptedAnswer Applied { get; } = new(HttpStatusCode.OK, AppliedBody);

    /// <summary>
    /// Gets the answer to a read of a key that does not exist.
    /// </summary>
    public static ConsulScriptedAnswer NotFound { get; } = new(HttpStatusCode.NotFound, "");

    /// <summary>
    /// Gets the answer to a request that the token may not make.
    /// </summary>
    public static ConsulScriptedAnswer Forbidden { get; } =
        new(HttpStatusCode.Forbidden, "Permission denied");

    /// <summary>
    /// Creates the answer of 200 with a body.
    /// </summary>
    /// <param name="body">The body.</param>
    /// <returns>The answer.</returns>
    public static ConsulScriptedAnswer Ok(string body) => new(HttpStatusCode.OK, body);

    /// <summary>
    /// Creates the answer to a read that found one key.
    /// </summary>
    /// <param name="entry">The key as the read found it.</param>
    /// <returns>The answer.</returns>
    public static ConsulScriptedAnswer Stored(ConsulKvEntry entry)
    {
        ConsulKvEntry[] entries = [entry];
        var body = JsonSerializer.Serialize(entries, ConsulJsonContext.Default.ConsulKvEntryArray);

        return new ConsulScriptedAnswer(HttpStatusCode.OK, body);
    }

    /// <summary>
    /// Creates the answer to a transaction that Consul applied, with one result for each entry.
    /// </summary>
    /// <param name="entries">The entries that the transaction's operations wrote.</param>
    /// <returns>The answer.</returns>
    public static ConsulScriptedAnswer AppliedWith(params ConsulKvEntry[] entries)
    {
        var results = new ConsulTxnResult[entries.Length];
        for (var position = 0; position < results.Length; position++)
        {
            results[position] = new ConsulTxnResult { Kv = entries[position] };
        }

        var response = new ConsulTxnResponse { Results = results };
        var body = JsonSerializer.Serialize(response, ConsulJsonContext.Default.ConsulTxnResponse);

        return new ConsulScriptedAnswer(HttpStatusCode.OK, body);
    }

    /// <summary>
    /// Creates the answer to a transaction that Consul rolled back because one operation failed.
    /// </summary>
    /// <param name="failed">The position of the operation that failed.</param>
    /// <returns>The answer.</returns>
    public static ConsulScriptedAnswer RolledBack(int failed)
    {
        var body = string.Create(
            CultureInfo.InvariantCulture,
            $$"""{"Results":null,"Errors":[{"OpIndex":{{failed}},"What":"failed"}]}"""
        );

        return new ConsulScriptedAnswer(HttpStatusCode.Conflict, body);
    }
}
