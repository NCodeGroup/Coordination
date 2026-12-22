// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Counters;

/// <summary>
/// The counters of the Consul provider: each is one key that holds its count, whose flags hold the deadline of the
/// increment that created it.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <exception cref="ArgumentNullException">The store is null.</exception>
// ADR-1015 rule 4, ADR-1040 rules 2 to 4 and 7, and ADR-1041 rules 6 and 7.
internal sealed class ConsulCounterService(ConsulStore store) : ICounterService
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
    /// The most operations of a batch's transaction for one counter: its check, its write and its expiry entry.
    /// </summary>
    private const int OperationsPerCounter = 3;

    /// <summary>
    /// The limit of an increment that has none: no count passes it, since a sum past it fails as an overflow first.
    /// </summary>
    private const long NoLimit = long.MaxValue;

    /// <summary>
    /// Gets the message that refuses a batch with too few or too many increments.
    /// </summary>
    public static string BatchSizeMessage { get; } =
        string.Create(
            CultureInfo.InvariantCulture,
            $"A batch has 1 to {CoordinationLimits.MaxBatchIncrements} increments."
        );

    /// <summary>
    /// Gets what the services of the primitives share.
    /// </summary>
    private ConsulStore Store { get; } = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>
    /// Gets the seam that sends the requests to Consul.
    /// </summary>
    private ConsulServer Server => Store.Server;

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    private ConsulKeys Keys => Store.Keys;

    /// <summary>
    /// Gets the index that records the expiry of the keys that carry a deadline.
    /// </summary>
    private ConsulExpiryIndex Expiry => Store.Expiry;

    /// <summary>
    /// Gets the clock that the deadlines are measured on.
    /// </summary>
    private TimeProvider Time => Store.Time;

    /// <summary>
    /// Gets the loop that repeats an attempt that another writer's change stopped.
    /// </summary>
    private ConsulConflicts Conflicts => Store.Conflicts;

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
        ConsulCall.Check(options, cancellationToken);

        var increment = new CounterIncrement(key, amount, NoLimit, timeToLive);
        CounterIncrement[] batch = [increment];
        var result = await Conflicts
            .RunAsync(token => ApplyOnceAsync(batch, token), cancellationToken)
            .ConfigureAwait(false);

        return result.Counts[0];
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one consistent read of the counter's key, and a counter without a key, or whose key is past
    /// its deadline, counts 0.
    /// </remarks>
    public async ValueTask<long> ReadAsync(
        CoordinationKey key,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ConsulCall.Check(options, cancellationToken);

        var path = Keys.ForKey(key, ConsulKeys.Counters);
        var now = ConsulDeadline.Now(Time);
        var read = new ConsulRead { Consistent = true };
        var found = await Server.ReadAsync(path, read, cancellationToken).ConfigureAwait(false);
        if (found.Entries.IsEmpty || ConsulDeadline.IsPast(found.Entries[0].Flags, now))
        {
            return 0;
        }

        return ConsulStates.CountOf(found.Entries[0]);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one delete of the counter's key, which succeeds when none exists; the sweep deletes the key's
    /// expiry entry.
    /// </remarks>
    public async ValueTask ResetAsync(
        CoordinationKey key,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ConsulCall.Check(options, cancellationToken);

        var path = Keys.ForKey(key, ConsulKeys.Counters);

        await Server.DeleteAsync(path, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads every counter of the batch, decides the batch here exactly as the in-process service does,
    /// and writes the changed counters in one transaction that holds only while no counter changed, and repeats while
    /// one did. A sum past <see cref="long.MaxValue"/> fails as <c>limit-exceeded</c>, not applied.
    /// </remarks>
    public async ValueTask<CounterBatchResult> IncrementBatchAsync(
        IReadOnlyList<CounterIncrement> increments,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        var batch = ValidateBatch(increments);
        ConsulCall.Check(options, cancellationToken);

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

        var batch = new CounterIncrement[increments.Count];

        Keyspace? keyspace = null;
        for (var position = 0; position < batch.Length; position++)
        {
            var increment = increments[position];
            if (increment is null)
            {
                throw new ArgumentException(NullIncrementMessage, nameof(increments));
            }

            keyspace ??= increment.Key.Keyspace;
            if (increment.Key.Keyspace != keyspace)
            {
                throw new ArgumentException(OneKeyspaceMessage, nameof(increments));
            }

            batch[position] = increment;
        }

        return batch;
    }

    /// <summary>
    /// Returns the check that guards a counter's write: absent, before its deadline or past it, as the attempt read
    /// it.
    /// </summary>
    /// <param name="counter">The counter.</param>
    /// <returns>
    /// A <c>check-not-exists</c> for an absent key, a <c>check-index</c> for a live one, and a <c>delete-cas</c> for
    /// one past its deadline, which the write then replaces.
    /// </returns>
    private static ConsulTxnKv Guard(ConsulCounterWrite counter)
    {
        if (counter.Stored is not { } stored)
        {
            return ConsulOperations.CheckNotExists(counter.Path);
        }

        return ConsulOperations.Guard(counter.Path, stored, counter.Live);
    }

    /// <summary>
    /// Makes one attempt to apply a batch.
    /// </summary>
    /// <param name="batch">The increments of the batch.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the write held, and the result of the batch.</returns>
    /// <exception cref="CoordinationException">
    /// A request failed, or a sum would pass <see cref="long.MaxValue"/>.
    /// </exception>
    private async ValueTask<(bool Done, CounterBatchResult Result)> ApplyOnceAsync(
        CounterIncrement[] batch,
        CancellationToken cancellationToken
    )
    {
        var now = ConsulDeadline.Now(Time);
        var counters = new List<ConsulCounterWrite>(batch.Length);
        var index = GroupByKey(batch, counters);

        await ReadCountersAsync(counters, now, cancellationToken).ConfigureAwait(false);

        var (written, result) = Decide(batch, index);
        var applied = await WriteCountersAsync(written, now, cancellationToken)
            .ConfigureAwait(false);

        return (applied, result);
    }

    /// <summary>
    /// Gives each key of a batch one counter, in the order that the batch first names it.
    /// </summary>
    /// <param name="batch">The increments of the batch.</param>
    /// <param name="counters">The list that receives each counter once, in that order.</param>
    /// <returns>The counters by their keys.</returns>
    private Dictionary<CoordinationKey, ConsulCounterWrite> GroupByKey(
        CounterIncrement[] batch,
        List<ConsulCounterWrite> counters
    )
    {
        var index = new Dictionary<CoordinationKey, ConsulCounterWrite>(batch.Length);
        foreach (var increment in batch)
        {
            if (index.ContainsKey(increment.Key))
            {
                continue;
            }

            var path = Keys.ForKey(increment.Key, ConsulKeys.Counters);
            var counter = new ConsulCounterWrite(increment.Key, path, increment.TimeToLive);
            index.Add(increment.Key, counter);
            counters.Add(counter);
        }

        return index;
    }

    /// <summary>
    /// Decides a batch from its counters as an attempt read them: adds each increment in order, and stops after the
    /// first that passes its limit.
    /// </summary>
    /// <param name="batch">The increments of the batch.</param>
    /// <param name="index">The counters of the batch by their keys, as the attempt read them.</param>
    /// <returns>The counters to write, with their new counts, and the result of the batch.</returns>
    /// <exception cref="CoordinationException">A sum would pass <see cref="long.MaxValue"/>.</exception>
    private static (List<ConsulCounterWrite> Written, CounterBatchResult Result) Decide(
        CounterIncrement[] batch,
        Dictionary<CoordinationKey, ConsulCounterWrite> index
    )
    {
        var counts = new List<long>(batch.Length);
        var written = new List<ConsulCounterWrite>(index.Count);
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

        var result = new CounterBatchResult(counts) { ExceededIndex = exceeded };

        return (written, result);
    }

    /// <summary>
    /// Reads the counters of a batch, all at once, and records each as it was read.
    /// </summary>
    /// <param name="counters">The counters of the batch, which this method fills in.</param>
    /// <param name="now">The instant that the attempt read, as Unix milliseconds.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>A task that completes when every counter is read.</returns>
    /// <exception cref="CoordinationException">A request failed, or a value isn't one the provider wrote.</exception>
    private async ValueTask ReadCountersAsync(
        List<ConsulCounterWrite> counters,
        long now,
        CancellationToken cancellationToken
    )
    {
        // The reads only choose the indexes that the transaction's checks name, so they need not be consistent.
        var read = new ConsulRead();
        var reads = new Task<ConsulKvRead>[counters.Count];
        for (var position = 0; position < counters.Count; position++)
        {
            var path = counters[position].Path;
            reads[position] = Server.ReadAsync(path, read, cancellationToken).AsTask();
        }

        var found = await Task.WhenAll(reads).ConfigureAwait(false);
        for (var position = 0; position < counters.Count; position++)
        {
            var counter = counters[position];
            var entries = found[position].Entries;
            var stored = entries.IsEmpty ? null : entries[0];

            counter.Stored = stored;
            counter.Live = stored is not null && !ConsulDeadline.IsPast(stored.Flags, now);
            counter.Count = counter.Live ? ConsulStates.CountOf(stored) : 0;
        }
    }

    /// <summary>
    /// Writes the changed counters of a batch in one transaction that holds only while none of them changed.
    /// </summary>
    /// <param name="written">The counters to write, with the counts to write.</param>
    /// <param name="now">The instant that the attempt read, as Unix milliseconds.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>True when the transaction held; false when another writer changed a counter.</returns>
    /// <exception cref="CoordinationException">The request failed, or Consul refused a write.</exception>
    private async ValueTask<bool> WriteCountersAsync(
        List<ConsulCounterWrite> written,
        long now,
        CancellationToken cancellationToken
    )
    {
        // The checks come first, a check per counter, then the writes and an expiry entry for each counter the
        // transaction creates or replaces, then the keyspace's registration once.
        var operations = new List<ConsulTxnKv>((written.Count * OperationsPerCounter) + 1);
        foreach (var counter in written)
        {
            var guard = Guard(counter);
            operations.Add(guard);
        }

        var keyspacePath = Keys.ForKeyspace(written[0].Key.Keyspace);
        var expires = false;
        foreach (var counter in written)
        {
            var value = ConsulStates.WriteCount(counter.Key, counter.Count);
            if (counter.Live && counter.Stored is { } stored)
            {
                var kept = ConsulOperations.Set(counter.Path, value, stored.Flags);
                operations.Add(kept);
                continue;
            }

            var deadline = ConsulDeadline.From(now, counter.TimeToLive);
            var created = ConsulOperations.Set(counter.Path, value, deadline);
            operations.Add(created);
            var expiring = new ConsulExpiringKey(keyspacePath, counter.Path, deadline);
            Expiry.AddEntry(operations, expiring);
            expires = true;
        }

        if (expires)
        {
            Expiry.AddRegistration(operations, keyspacePath);
        }

        // Only a transaction that writes a deadline holds the keyspace's registration, so only it marks the keyspace
        // registered.
        var failed = expires
            ? await Store
                .TransactExpiringAsync(operations, keyspacePath, cancellationToken)
                .ConfigureAwait(false)
            : await Store.TransactAsync(operations, cancellationToken).ConfigureAwait(false);

        return failed == ConsulStore.Applied;
    }
}
