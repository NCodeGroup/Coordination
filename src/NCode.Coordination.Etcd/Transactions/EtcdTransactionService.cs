// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Records;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Transactions;

/// <summary>
/// Serves transactions: each one is one etcd transaction, whatever the partitions of its keys.
/// </summary>
/// <param name="server">The seam that sends the requests to etcd.</param>
/// <param name="leases">The leases that the puts with a time to live attach their keys to.</param>
/// <param name="keys">The names of the etcd keys.</param>
// ADR-1014 rules 5 and 6, and ADR-1048 rules 3, 7 and 8.
internal sealed class EtcdTransactionService(EtcdServer server, EtcdLeases leases, EtcdKeys keys)
    : ITransactionService
{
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
        var success = ToOperations(transaction.OnSuccess, leases);
        var failure = ToOperations(transaction.OnFailure, leases);
        var request = new EtcdTxnRequest
        {
            Compare = compares,
            Success = success,
            Failure = failure,
        };
        var response = await Server.TxnAsync(request, cancellationToken).ConfigureAwait(false);

        var status = response.Succeeded ? TransactionStatus.Succeeded : TransactionStatus.Failed;
        var revision = EtcdRecordRequests.RevisionOf(response.Header, true);
        return new TransactionResult(status, revision);
    }

    /// <summary>
    /// Adds the time to live of each write of a branch that has one, refusing a write bound to a session.
    /// </summary>
    /// <param name="writes">The writes of the branch.</param>
    /// <param name="timesToLive">The times to live that the writes' times to live are added to.</param>
    /// <exception cref="CoordinationException">A write is bound to a session, which is unsupported.</exception>
    private static void AddTimesToLive(
        ImmutableArray<RecordWrite> writes,
        List<TimeToLive> timesToLive
    )
    {
        foreach (var write in writes)
        {
            if (write.Lifetime is not { } lifetime)
            {
                continue;
            }

            EtcdRecordService.RefuseSession(lifetime);
            if (lifetime.TimeToLive is { } timeToLive)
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
