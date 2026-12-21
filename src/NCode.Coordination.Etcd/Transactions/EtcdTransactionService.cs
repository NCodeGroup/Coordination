// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Text.Json;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Records;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Sessions;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Transactions;

/// <summary>
/// Serves transactions: each one is one etcd transaction, whatever the partitions of its keys. A branch that binds
/// records to sessions is one nested transaction that writes only while each session's marker key is present.
/// </summary>
/// <param name="server">The seam that sends the requests to etcd.</param>
/// <param name="leases">The leases that the puts with a time to live attach their keys to.</param>
/// <param name="keys">The names of the etcd keys.</param>
// ADR-1014 rules 5 and 6, ADR-1048 rules 3, 7 and 8, and ADR-1050 rule 3.
internal sealed class EtcdTransactionService(EtcdServer server, EtcdLeases leases, EtcdKeys keys)
    : ITransactionService
{
    /// <summary>
    /// The message of the failure of an answer whose applied branch holds no nested transaction's result.
    /// </summary>
    public const string NoNestedResultMessage =
        "The etcd server answered a transaction whose branch binds records to sessions without the result of its nested transaction.";

    /// <summary>
    /// Determines whether a branch holds a write bound to a session.
    /// </summary>
    /// <param name="writes">The writes of the branch.</param>
    /// <returns>True when a write's lifetime names a session.</returns>
    private static bool BindsToSession(ImmutableArray<RecordWrite> writes)
    {
        foreach (var write in writes)
        {
            if (write.Lifetime?.Session is not null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Reads whether the nested transaction of the branch that applied found every session's marker key present.
    /// </summary>
    /// <param name="response">The answer of the transaction.</param>
    /// <returns>True when the branch's nested transaction succeeded.</returns>
    /// <exception cref="CoordinationException">
    /// The answer holds no nested transaction's result, which is unavailable with the outcome unknown.
    /// </exception>
    private static bool AppliedNestedBranch(EtcdTxnResponse response)
    {
        if (response.Responses is [{ ResponseTxn: { } nested }])
        {
            return nested.Succeeded;
        }

        var inner = new JsonException(NoNestedResultMessage);
        throw EtcdFailures.Lost(inner, true);
    }

    /// <summary>
    /// Reads the lease of the session that a write binds its record to.
    /// </summary>
    /// <param name="write">The write.</param>
    /// <param name="session">The session that the write's lifetime names.</param>
    /// <returns>The ID of the session's lease, or 0 for a session the provider never issued in the keyspace.</returns>
    private static long SessionLeaseOf(RecordWrite write, SessionId session) =>
        EtcdSessionIds.TryParse(session, write.Key.Keyspace, out var lease) ? lease : 0;

    /// <summary>
    /// Gets the seam that sends the requests to etcd.
    /// </summary>
    private EtcdServer Server { get; } = server;

    /// <summary>
    /// Gets the leases that the puts with a time to live attach their keys to.
    /// </summary>
    private EtcdLeases Leases { get; } = leases;

    /// <summary>
    /// Gets the names of the etcd keys.
    /// </summary>
    private EtcdKeys Keys { get; } = keys;

    /// <inheritdoc />
    public async ValueTask<TransactionResult> ExecuteAsync(
        RecordTransaction transaction,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(transaction);
        EtcdCall.Check(options, cancellationToken);

        var writeCount = transaction.OnSuccess.Length + transaction.OnFailure.Length;
        var timesToLive = new List<TimeToLive>(writeCount);
        AddTimesToLive(transaction.OnSuccess, timesToLive);
        AddTimesToLive(transaction.OnFailure, timesToLive);

        var compares = new EtcdCompare[transaction.Conditions.Length];
        for (var index = 0; index < compares.Length; index++)
        {
            var condition = transaction.Conditions[index];
            compares[index] = ToCompare(condition);
        }

        return await Leases
            .AttachEachAsync(
                timesToLive,
                (ids, token) => SendAsync(transaction, compares, ids, token),
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Sends the transaction as one etcd transaction.
    /// </summary>
    /// <param name="transaction">The transaction.</param>
    /// <param name="compares">The etcd comparisons of the transaction's conditions.</param>
    /// <param name="leases">The ID of the lease of each time to live, keyed by its whole seconds.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Which branch applied, and the revision after the transaction.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    private async ValueTask<TransactionResult> SendAsync(
        RecordTransaction transaction,
        EtcdCompare[] compares,
        IReadOnlyDictionary<long, long> leases,
        CancellationToken cancellationToken
    )
    {
        var success = ToBranch(transaction.OnSuccess, leases);
        var failure = ToBranch(transaction.OnFailure, leases);
        var request = new EtcdTxnRequest
        {
            Compare = compares,
            Success = success,
            Failure = failure,
        };
        var response = await Server.TxnAsync(request, cancellationToken).ConfigureAwait(false);

        var applied = response.Succeeded ? transaction.OnSuccess : transaction.OnFailure;
        var status = response.Succeeded ? TransactionStatus.Succeeded : TransactionStatus.Failed;
        if (BindsToSession(applied) && !AppliedNestedBranch(response))
        {
            status = TransactionStatus.SessionEnded;
        }

        var revision = EtcdRecordRequests.RevisionOf(response.Header, true);
        return new TransactionResult(status, revision);
    }

    /// <summary>
    /// Converts the writes of a branch to the etcd operations of the branch: the writes themselves, or, when a write
    /// is bound to a session, one nested transaction that makes them only while each session's marker key is present.
    /// </summary>
    /// <param name="writes">The writes of the branch.</param>
    /// <param name="leases">The ID of the lease of each time to live, keyed by its whole seconds.</param>
    /// <returns>The operations of the branch.</returns>
    /// <exception cref="ArgumentException">A write is of a kind that the provider doesn't know.</exception>
    private EtcdRequestOp[] ToBranch(
        ImmutableArray<RecordWrite> writes,
        IReadOnlyDictionary<long, long> leases
    )
    {
        var operations = ToOperations(writes, leases);
        if (!BindsToSession(writes))
        {
            return operations;
        }

        var markers = new Dictionary<long, EtcdCompare>(writes.Length);
        foreach (var write in writes)
        {
            if (write.Lifetime?.Session is not { } session)
            {
                continue;
            }

            var lease = SessionLeaseOf(write, session);
            if (markers.ContainsKey(lease))
            {
                continue;
            }

            // A session the provider never issued in the keyspace takes lease 0, whose marker etcd never holds, so the
            // nested transaction fails and writes nothing.
            var id = EtcdSessionIds.Format(lease);
            var marker = Keys.ForSession(write.Key.Keyspace, id);
            markers[lease] = EtcdCompares.Present(marker);
        }

        var compares = new EtcdCompare[markers.Count];
        markers.Values.CopyTo(compares, 0);
        var nested = new EtcdTxnRequest { Compare = compares, Success = operations };

        return [new EtcdRequestOp { RequestTxn = nested }];
    }

    /// <summary>
    /// Adds the time to live of each write of a branch that has one.
    /// </summary>
    /// <param name="writes">The writes of the branch.</param>
    /// <param name="timesToLive">The times to live that the writes' times to live are added to.</param>
    private static void AddTimesToLive(
        ImmutableArray<RecordWrite> writes,
        List<TimeToLive> timesToLive
    )
    {
        foreach (var write in writes)
        {
            if (write.Lifetime?.TimeToLive is { } timeToLive)
            {
                timesToLive.Add(timeToLive);
            }
        }
    }

    /// <summary>
    /// Converts the writes of a branch to etcd operations.
    /// </summary>
    /// <param name="writes">The writes of the branch.</param>
    /// <param name="leases">The ID of the lease of each time to live, keyed by its whole seconds.</param>
    /// <returns>The operations, in the order of the writes.</returns>
    /// <exception cref="ArgumentException">A write is of a kind that the provider doesn't know.</exception>
    private EtcdRequestOp[] ToOperations(
        ImmutableArray<RecordWrite> writes,
        IReadOnlyDictionary<long, long> leases
    )
    {
        var operations = new EtcdRequestOp[writes.Length];
        for (var index = 0; index < operations.Length; index++)
        {
            var write = writes[index];
            operations[index] = ToOperation(write, leases);
        }

        return operations;
    }

    /// <summary>
    /// Converts a condition to an etcd comparison.
    /// </summary>
    /// <param name="condition">The condition.</param>
    /// <returns>The comparison.</returns>
    /// <exception cref="ArgumentException">The condition is of a kind that the provider doesn't know.</exception>
    private EtcdCompare ToCompare(RecordCondition condition)
    {
        var name = Keys.ForKey(condition.Key, EtcdKeys.Records);

        switch (condition.Kind)
        {
            case RecordConditionKind.Absent:
                return EtcdRecordRequests.Absent(name);
            case RecordConditionKind.RevisionEquals when condition.Revision is { } revision:
                return EtcdRecordRequests.RevisionEquals(name, revision.Value);
            case RecordConditionKind.ValueEquals:
                var envelope = EtcdRecordEnvelope.Write(condition.Key, condition.Value);
                return EtcdRecordRequests.ValueEquals(name, envelope);
            default:
                throw new ArgumentException(
                    $"The condition kind '{condition.Kind}' is not one the etcd provider knows.",
                    nameof(condition)
                );
        }
    }

    /// <summary>
    /// Converts a write to an etcd operation.
    /// </summary>
    /// <param name="write">The write.</param>
    /// <param name="leases">The ID of the lease of each time to live, keyed by its whole seconds.</param>
    /// <returns>The operation.</returns>
    /// <exception cref="ArgumentException">The write is of a kind that the provider doesn't know.</exception>
    private EtcdRequestOp ToOperation(RecordWrite write, IReadOnlyDictionary<long, long> leases)
    {
        var name = Keys.ForKey(write.Key, EtcdKeys.Records);

        switch (write.Kind)
        {
            case RecordWriteKind.Put:
                var lease = 0L;
                if (write.Lifetime?.TimeToLive is { } timeToLive)
                {
                    var seconds = EtcdLeaseTerm.ToSeconds(timeToLive.Duration);
                    lease = leases[seconds];
                }
                else if (write.Lifetime?.Session is { } session)
                {
                    lease = SessionLeaseOf(write, session);
                }

                var envelope = EtcdRecordEnvelope.Write(write.Key, write.Value);
                return EtcdRecordRequests.Put(name, envelope, lease);
            case RecordWriteKind.Delete:
                return EtcdRecordRequests.Delete(name);
            default:
                throw new ArgumentException(
                    $"The write kind '{write.Kind}' is not one the etcd provider knows.",
                    nameof(write)
                );
        }
    }
}
