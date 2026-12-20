// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Values;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Counters;

/// <summary>
/// The counters of the etcd provider: each is one key that holds its count, attached to a lease that lasts the time to
/// live of the increment that created it.
/// </summary>
/// <param name="server">The seam to etcd.</param>
/// <param name="leases">The lease layer over the seam.</param>
/// <param name="keys">The key encoding under the provider's prefix.</param>
/// <param name="conflicts">The loop that repeats an attempt that another writer's change stopped.</param>
/// <exception cref="ArgumentNullException">The server, the leases, the keys or the conflicts are null.</exception>
// ADR-1015 rule 4, ADR-1048 rules 4 and 7 and ADR-1049 rule 8.
internal sealed class EtcdCounterService(
    EtcdServer server,
    EtcdLeases leases,
    EtcdKeys keys,
    EtcdConflicts conflicts
) : ICounterService
{
    /// <summary>
    /// The message that refuses a batch holding a null increment.
    /// </summary>
    public const string NullIncrementMessage = "A batch holds no null increment.";

    /// <summary>
    /// The message that refuses a batch whose increments are in more than one keyspace.
    /// </summary>
    public const string OneKeyspaceMessage = "Every increment of a batch is in one keyspace.";

    /// <summary>
    /// The message of the failure when a sum would pass the largest count.
    /// </summary>
    public const string OverflowMessage = "The counter would pass the largest count.";

    /// <summary>
    /// The message of the failure when etcd answers the read of a batch without a range that the read asked for.
    /// </summary>
    public const string MissingRangeMessage =
        "The etcd server answered the read of a batch's counters without a range it asked for.";

    /// <summary>
    /// Gets the message that refuses a batch with too few or too many increments.
    /// </summary>
    public static string BatchSizeMessage { get; } =
        $"A batch has 1 to {CoordinationLimits.MaxBatchIncrements} increments.";

    /// <summary>
    /// Gets the seam to etcd.
    /// </summary>
    private EtcdServer Server { get; } = server ?? throw new ArgumentNullException(nameof(server));

    /// <summary>
    /// Gets the lease layer over the seam.
    /// </summary>
    private EtcdLeases Leases { get; } = leases ?? throw new ArgumentNullException(nameof(leases));

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    private EtcdKeys Keys { get; } = keys ?? throw new ArgumentNullException(nameof(keys));

    /// <summary>
    /// Gets the loop that repeats an attempt that another writer's change stopped.
    /// </summary>
    private EtcdConflicts Conflicts { get; } =
        conflicts ?? throw new ArgumentNullException(nameof(conflicts));

    /// <inheritdoc />
    /// <remarks>
    /// The operation is a batch of one increment, which has no limit that stops it.
    /// </remarks>
    public async ValueTask<long> IncrementAsync(
        CoordinationKey key,
        long amount,
        TimeToLive timeToLive,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(timeToLive);
        ArgumentOutOfRangeException.ThrowIfLessThan(amount, 1);
        EtcdCall.Check(options, cancellationToken);

        CounterIncrement[] batch = [new CounterIncrement(key, amount, long.MaxValue, timeToLive)];
        var result = await Conflicts
            .RunAsync(token => ApplyOnceAsync(batch, token), cancellationToken)
            .ConfigureAwait(false);

        return result.Counts[0];
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one range of the counter's key, and a counter without a key counts 0.
    /// </remarks>
    public async ValueTask<long> ReadAsync(
        CoordinationKey key,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        EtcdCall.Check(options, cancellationToken);

        var name = Keys.ForKey(key, EtcdKeys.Counters);
        var range = await Server
            .RangeAsync(new EtcdRangeRequest { Key = name }, cancellationToken)
            .ConfigureAwait(false);

        return range.Kvs.Length > 0 ? EtcdStates.Read(range.Kvs[0].Value).Count : 0;
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one delete of the counter's key, which succeeds when none exists.
    /// </remarks>
    public async ValueTask ResetAsync(
        CoordinationKey key,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        EtcdCall.Check(options, cancellationToken);

        var name = Keys.ForKey(key, EtcdKeys.Counters);

        await Server
            .DeleteRangeAsync(new EtcdDeleteRangeRequest { Key = name }, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads every counter of the batch in one read-only transaction, decides the batch here exactly as
    /// the in-process service does, and writes the changed counters in one transaction that holds only while no other
    /// writer changed a counter, and repeats while one did. A sum past <see cref="long.MaxValue"/> fails as
    /// <c>limit-exceeded</c>, not applied.
    /// </remarks>
    public async ValueTask<CounterBatchResult> IncrementBatchAsync(
        IReadOnlyList<CounterIncrement> increments,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        var batch = ValidateBatch(increments);
        EtcdCall.Check(options, cancellationToken);

        return await Conflicts
            .RunAsync(token => ApplyOnceAsync(batch, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Checks that a batch has a valid number of increments, that none is null, and that every one is in one keyspace.
    /// </summary>
    /// <param name="increments">The increments of the batch.</param>
    /// <returns>A copy of the increments.</returns>
    /// <exception cref="ArgumentNullException">The increments are null.</exception>
    /// <exception cref="ArgumentException">
    /// The batch has too few or too many increments, holds a null one, or spans keyspaces.
    /// </exception>
    private static CounterIncrement[] ValidateBatch(IReadOnlyList<CounterIncrement> increments)
    {
        ArgumentNullException.ThrowIfNull(increments);

        if (increments.Count < 1 || increments.Count > CoordinationLimits.MaxBatchIncrements)
        {
            throw new ArgumentException(BatchSizeMessage, nameof(increments));
        }

        CounterIncrement[] batch = [.. increments];

        Keyspace? keyspace = null;
        foreach (var increment in batch)
        {
            if (increment is null)
            {
                throw new ArgumentException(NullIncrementMessage, nameof(increments));
            }

            keyspace ??= increment.Key.Keyspace;
            if (increment.Key.Keyspace != keyspace)
            {
                throw new ArgumentException(OneKeyspaceMessage, nameof(increments));
            }
        }

        return batch;
    }

    /// <summary>
    /// Makes one attempt to apply a batch.
    /// </summary>
    /// <param name="batch">The increments of the batch.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the write held, and the result of the batch.</returns>
    /// <exception cref="CoordinationException">The request failed, or a sum would pass <see cref="long.MaxValue"/>.</exception>
    private async ValueTask<(bool Done, CounterBatchResult Result)> ApplyOnceAsync(
        CounterIncrement[] batch,
        CancellationToken cancellationToken
    )
    {
        var counters = new List<EtcdCounterWrite>();
        var index = new Dictionary<CoordinationKey, EtcdCounterWrite>();
        foreach (var increment in batch)
        {
            if (index.ContainsKey(increment.Key))
            {
                continue;
            }

            var name = Keys.ForKey(increment.Key, EtcdKeys.Counters);
            var counter = new EtcdCounterWrite(increment.Key, name, increment.TimeToLive);
            index.Add(increment.Key, counter);
            counters.Add(counter);
        }

        await ReadCountersAsync(counters, cancellationToken).ConfigureAwait(false);

        var counts = new List<long>(batch.Length);
        var written = new List<EtcdCounterWrite>();
        int? exceeded = null;

        for (var position = 0; position < batch.Length; position++)
        {
            var increment = batch[position];
            var counter = index[increment.Key];
            if (counter.Count > long.MaxValue - increment.Amount)
            {
                throw new CoordinationException(
                    CoordinationErrorCodes.LimitExceeded,
                    outcomeUnknown: false,
                    OverflowMessage
                );
            }

            counter.Count += increment.Amount;
            if (!written.Contains(counter))
            {
                written.Add(counter);
            }

            counts.Add(counter.Count);
            if (counter.Count > increment.Limit)
            {
                exceeded = position;
                break;
            }
        }

        var succeeded = await WriteCountersAsync(written, cancellationToken).ConfigureAwait(false);

        return (succeeded, new CounterBatchResult(counts) { ExceededIndex = exceeded });
    }

    /// <summary>
    /// Reads the counters of a batch in one transaction that only reads, and records each as it was read.
    /// </summary>
    /// <param name="counters">The counters of the batch, which this method fills in.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <exception cref="CoordinationException">
    /// The request failed, or etcd answered without a range that the read asked for.
    /// </exception>
    private async ValueTask ReadCountersAsync(
        List<EtcdCounterWrite> counters,
        CancellationToken cancellationToken
    )
    {
        var request = new EtcdTxnRequest
        {
            Success =
            [
                .. counters.Select(counter => new EtcdRequestOp
                {
                    RequestRange = new EtcdRangeRequest { Key = counter.Name },
                }),
            ],
        };

        var response = await Server.ReadTxnAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.Responses.Length != counters.Count)
        {
            throw MissingRange();
        }

        for (var position = 0; position < counters.Count; position++)
        {
            var range = response.Responses[position].ResponseRange ?? throw MissingRange();
            var counter = counters[position];

            counter.Stored = range.Kvs.Length > 0 ? range.Kvs[0] : null;
            counter.Count = counter.Stored is null
                ? 0
                : EtcdStates.Read(counter.Stored.Value).Count;
        }
    }

    /// <summary>
    /// Writes the changed counters of a batch in one transaction that holds only while none of them changed.
    /// </summary>
    /// <param name="written">The counters to write, with the counts to write.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>True when the transaction held; false when another writer changed a counter.</returns>
    /// <exception cref="CoordinationException">The request failed, or a lease ended before the write reached it.</exception>
    private async ValueTask<bool> WriteCountersAsync(
        List<EtcdCounterWrite> written,
        CancellationToken cancellationToken
    )
    {
        var terms = new List<EtcdCounterWrite>();
        var termIndexes = new Dictionary<long, int>();
        foreach (var counter in written)
        {
            if (counter.Stored is null && termIndexes.TryAdd(counter.Seconds, terms.Count))
            {
                terms.Add(counter);
            }
        }

        var leases = new long[terms.Count];

        return await AttachEachAsync(
                terms,
                0,
                leases,
                token => TxnAsync(written, termIndexes, leases, token),
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Attaches the lease of each term in turn, nested, and then runs the write with every lease attached.
    /// </summary>
    /// <param name="terms">The first absent counter of each distinct whole-second term.</param>
    /// <param name="index">The index of the term to attach next.</param>
    /// <param name="leases">The ID of the lease of each term, which this method fills in.</param>
    /// <param name="write">The write, which runs once every term has a lease.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>What the write returned.</returns>
    /// <exception cref="CoordinationException">The request failed, or a lease ended before the write reached it.</exception>
    private async ValueTask<bool> AttachEachAsync(
        List<EtcdCounterWrite> terms,
        int index,
        long[] leases,
        Func<CancellationToken, ValueTask<bool>> write,
        CancellationToken cancellationToken
    )
    {
        if (index >= terms.Count)
        {
            return await write(cancellationToken).ConfigureAwait(false);
        }

        return await Leases
            .AttachAsync(
                terms[index].TimeToLive,
                (lease, token) =>
                {
                    leases[index] = lease;
                    return AttachEachAsync(terms, index + 1, leases, write, token);
                },
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Sends the transaction that writes the counters: a compare and a put for each.
    /// </summary>
    /// <param name="written">The counters to write, with the counts to write.</param>
    /// <param name="termIndexes">The index in <paramref name="leases"/> of the lease of each whole-second term.</param>
    /// <param name="leases">The ID of the lease of each term.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>True when the transaction held; false when another writer changed a counter.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    private async ValueTask<bool> TxnAsync(
        List<EtcdCounterWrite> written,
        Dictionary<long, int> termIndexes,
        long[] leases,
        CancellationToken cancellationToken
    )
    {
        var compares = new List<EtcdCompare>(written.Count);
        var operations = new List<EtcdRequestOp>(written.Count);
        foreach (var counter in written)
        {
            var value = EtcdStates.Write(counter.Key, counter.Count);
            if (counter.Stored is { } stored)
            {
                compares.Add(EtcdCompares.Unchanged(counter.Name, stored.ModRevision));
                operations.Add(
                    new EtcdRequestOp
                    {
                        RequestPut = new EtcdPutRequest
                        {
                            Key = counter.Name,
                            Value = value,
                            IgnoreLease = true,
                        },
                    }
                );
            }
            else
            {
                compares.Add(EtcdCompares.Absent(counter.Name));
                operations.Add(
                    new EtcdRequestOp
                    {
                        RequestPut = new EtcdPutRequest
                        {
                            Key = counter.Name,
                            Value = value,
                            Lease = leases[termIndexes[counter.Seconds]],
                        },
                    }
                );
            }
        }

        var request = new EtcdTxnRequest { Compare = [.. compares], Success = [.. operations] };
        var response = await Server.TxnAsync(request, cancellationToken).ConfigureAwait(false);

        return response.Succeeded;
    }

    /// <summary>
    /// Creates the failure of an answer that lacks a range that the read asked for.
    /// </summary>
    /// <returns>The failure, which is <c>unavailable</c> and not applied.</returns>
    private static CoordinationException MissingRange() =>
        new(CoordinationErrorCodes.Unavailable, outcomeUnknown: false, MissingRangeMessage);
}
