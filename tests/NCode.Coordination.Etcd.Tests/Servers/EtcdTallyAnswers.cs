// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using NCode.Coordination.Etcd.Values;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Tests.Servers;

/// <summary>
/// Writes the answers that etcd gives to the transactions of a counter or a sequence, and reads the transactions that
/// a test's handler received.
/// </summary>
internal static class EtcdTallyAnswers
{
    /// <summary>
    /// The result of an operation that a test doesn't look at, such as a put.
    /// </summary>
    public const string Done = "{}";

    /// <summary>
    /// The result of the read of a counter or a sequence that is absent, or of turns when none waits.
    /// </summary>
    public const string Empty = """{"response_range":{}}""";

    /// <summary>
    /// The answer to a transaction whose compares held, which has no header and so no revision.
    /// </summary>
    public const string HeldWithoutRevision = """{"succeeded":true,"responses":[{}]}""";

    /// <summary>
    /// Returns the result of the read of a counter or a sequence.
    /// </summary>
    /// <param name="key">The key of the counter or the sequence.</param>
    /// <param name="count">The count it holds.</param>
    /// <param name="revision">The revision that last wrote it.</param>
    /// <returns>The result, as JSON.</returns>
    public static string Stored(CoordinationKey key, long count, long revision)
    {
        var value = EtcdStates.Write(key, count);
        var text = Convert.ToBase64String(value);

        return $$$"""{"response_range":{"kvs":[{"value":"{{{text}}}","mod_revision":"{{{revision}}}"}]}}""";
    }

    /// <summary>
    /// Returns the result of the read of the turns that wait under a counter or a sequence.
    /// </summary>
    /// <param name="revisions">The revision that created each turn.</param>
    /// <returns>The result, as JSON.</returns>
    public static string Turns(params IEnumerable<long> revisions)
    {
        var turns = revisions.Select(revision => $$"""{"create_revision":"{{revision}}"}""");
        var joined = string.Join(',', turns);

        return $$$"""{"response_range":{"kvs":[{{{joined}}}]}}""";
    }

    /// <summary>
    /// Returns the answer to a transaction whose compares held.
    /// </summary>
    /// <param name="revision">The revision of the transaction.</param>
    /// <param name="results">The result of each operation, as JSON.</param>
    /// <returns>The answer, as JSON.</returns>
    public static string Held(long revision, params IEnumerable<string> results) =>
        Answer(revision, "true", results);

    /// <summary>
    /// Returns the answer to a transaction whose compares did not hold.
    /// </summary>
    /// <param name="revision">The revision of the transaction.</param>
    /// <param name="results">The result of each operation, as JSON.</param>
    /// <returns>The answer, as JSON.</returns>
    public static string Refused(long revision, params IEnumerable<string> results) =>
        Answer(revision, "false", results);

    /// <summary>
    /// Returns the answer to the grant of a lease.
    /// </summary>
    /// <param name="id">The ID of the lease.</param>
    /// <param name="seconds">The time to live of the lease, in seconds.</param>
    /// <returns>The answer, as JSON.</returns>
    public static string Granted(long id, long seconds) =>
        $$"""{"ID":"{{id}}","TTL":"{{seconds}}"}""";

    /// <summary>
    /// Reads the transactions that a handler received, leaving out its other requests, such as a lease's grant.
    /// </summary>
    /// <param name="handler">The handler.</param>
    /// <returns>The transactions, in the order of the requests.</returns>
    public static List<EtcdTxnRequest> TransactionsOf(EtcdQueuedHandler handler)
    {
        List<EtcdTxnRequest> transactions = [];
        foreach (var (uri, body) in handler.Uris.Zip(handler.Bodies))
        {
            if (uri?.AbsolutePath != "/v3/kv/txn")
            {
                continue;
            }

            var request = JsonSerializer.Deserialize(body, EtcdJsonContext.Default.EtcdTxnRequest);
            Assert.NotNull(request);
            transactions.Add(request);
        }

        return transactions;
    }

    /// <summary>
    /// Reads the counts that a transaction writes when its compares hold.
    /// </summary>
    /// <param name="request">The transaction.</param>
    /// <returns>The count of each put, in order.</returns>
    public static List<long> CountsWritten(EtcdTxnRequest request)
    {
        List<long> counts = [];
        foreach (var operation in request.Success)
        {
            if (operation.RequestPut is { } put)
            {
                var state = EtcdStates.Read(put.Value);
                counts.Add(state.Count);
            }
        }

        return counts;
    }

    /// <summary>
    /// Returns the answer to a transaction.
    /// </summary>
    /// <param name="revision">The revision of the transaction.</param>
    /// <param name="succeeded">Whether the compares held, as JSON.</param>
    /// <param name="results">The result of each operation, as JSON.</param>
    /// <returns>The answer, as JSON.</returns>
    private static string Answer(long revision, string succeeded, IEnumerable<string> results)
    {
        var joined = string.Join(',', results);

        return $$$"""{"header":{"revision":"{{{revision}}}"},"succeeded":{{{succeeded}}},"responses":[{{{joined}}}]}""";
    }
}
