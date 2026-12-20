// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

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

        var timesToLive = new List<TimeToLive>();
        foreach (var write in transaction.OnSuccess.Concat(transaction.OnFailure))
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

        var compares = new List<EtcdCompare>(transaction.Conditions.Length);
        foreach (var condition in transaction.Conditions)
        {
            var compare = ToCompare(condition);
            compares.Add(compare);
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
        IReadOnlyList<EtcdCompare> compares,
        IReadOnlyDictionary<long, long> leases,
        CancellationToken cancellationToken
    )
    {
        var request = new EtcdTxnRequest
        {
            Compare = [.. compares],
            Success = [.. transaction.OnSuccess.Select(write => ToOperation(write, leases))],
            Failure = [.. transaction.OnFailure.Select(write => ToOperation(write, leases))],
        };
        var response = await Server.TxnAsync(request, cancellationToken).ConfigureAwait(false);

        var status = response.Succeeded ? TransactionStatus.Succeeded : TransactionStatus.Failed;
        var revision = EtcdRecordRequests.RevisionOf(response.Header, true);
        return new TransactionResult(status, revision);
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
                var lease = write.Lifetime?.TimeToLive is { } timeToLive
                    ? leases[EtcdLeaseTerm.ToSeconds(timeToLive.Duration)]
                    : 0;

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
