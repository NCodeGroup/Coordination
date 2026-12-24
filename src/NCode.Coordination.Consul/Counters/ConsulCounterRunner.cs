// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tallies;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Counters;

/// <summary>
/// Writes the increments of a group of calls to counters in one transaction: it reads each counter once, decides the
/// calls in order on what it read, and writes every counter that a call changed.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <param name="turns">The turns that an instance takes.</param>
/// <exception cref="ArgumentNullException">An argument is null.</exception>
// ADR-1064 rules 1 and 2, on ADR-1040 rules 2 to 4 and 7, and ADR-1041 rules 6 and 7.
internal sealed class ConsulCounterRunner(ConsulStore store, ConsulTurns turns)
    : ConsulTallyRunner<CounterIncrement[], CounterBatchResult>(store, turns, ConsulKeys.Counters)
{
    /// <summary>
    /// The message of the failure when a sum would pass the largest count.
    /// </summary>
    public const string OverflowMessage = "The counter would pass the largest count.";

    /// <summary>
    /// The most operations of a group's transaction for one counter: its check, its write and its expiry entry.
    /// </summary>
    public const int OperationsPerCounter = 3;

    /// <summary>
    /// The most counters that one group writes: each takes <see cref="OperationsPerCounter"/> operations, and the
    /// transaction also holds the keyspace's registration and a turn's check, which together stay within the 64
    /// operations that Consul accepts.
    /// </summary>
    public const int MaxCounters = 20;

    /// <inheritdoc />
    protected override async ValueTask<ConsulTallyResult<CounterBatchResult>[]?> TryAsync(
        IReadOnlyList<ConsulTallyCall<CounterIncrement[], CounterBatchResult>> calls,
        ConsulTxnKv? turnGuard,
        CancellationToken cancellationToken
    )
    {
        var now = ConsulDeadline.Now(Store.Time);
        var counters = new List<ConsulCounterWrite>(MaxCounters);
        var index = GroupByKey(calls, counters);

        await ReadCountersAsync(counters, now, cancellationToken).ConfigureAwait(false);

        var results = new ConsulTallyResult<CounterBatchResult>[calls.Count];
        var written = new List<ConsulCounterWrite>(counters.Count);
        for (var position = 0; position < calls.Count; position++)
        {
            results[position] = Decide(calls[position].Input, index, written);
        }

        if (written.Count == 0)
        {
            return results;
        }

        var applied = await WriteCountersAsync(written, now, turnGuard, cancellationToken)
            .ConfigureAwait(false);

        return applied ? results : null;
    }

    private Dictionary<CoordinationKey, ConsulCounterWrite> GroupByKey(
        IReadOnlyList<ConsulTallyCall<CounterIncrement[], CounterBatchResult>> calls,
        List<ConsulCounterWrite> counters
    )
    {
        var index = new Dictionary<CoordinationKey, ConsulCounterWrite>(MaxCounters);
        foreach (var call in calls)
        {
            foreach (var increment in call.Input)
            {
                if (index.ContainsKey(increment.Key))
                {
                    continue;
                }

                var path = Store.Keys.ForKey(increment.Key, ConsulKeys.Counters);
                var counter = new ConsulCounterWrite(increment.Key, path, increment.TimeToLive);
                index.Add(increment.Key, counter);
                counters.Add(counter);
            }
        }

        return index;
    }

    // A call that would pass the largest count fails alone: its increments are taken back, so the calls after it
    // decide on what the calls before it wrote.
    private static ConsulTallyResult<CounterBatchResult> Decide(
        CounterIncrement[] batch,
        Dictionary<CoordinationKey, ConsulCounterWrite> index,
        List<ConsulCounterWrite> written
    )
    {
        var counts = new List<long>(batch.Length);
        int? exceeded = null;

        for (var position = 0; position < batch.Length; position++)
        {
            var increment = batch[position];
            var counter = index[increment.Key];
            if (counter.Count > long.MaxValue - increment.Amount)
            {
                for (var undone = 0; undone < position; undone++)
                {
                    index[batch[undone].Key].Count -= batch[undone].Amount;
                }

                var error = new CoordinationException(
                    CoordinationErrorCodes.LimitExceeded,
                    outcomeUnknown: false,
                    OverflowMessage
                );

                return new ConsulTallyResult<CounterBatchResult> { Error = error };
            }

            counter.Count += increment.Amount;
            counts.Add(counter.Count);
            if (counter.Count > increment.Limit)
            {
                exceeded = position;
                break;
            }
        }

        for (var position = 0; position < counts.Count; position++)
        {
            var counter = index[batch[position].Key];
            if (!written.Contains(counter))
            {
                written.Add(counter);
            }
        }

        var result = new CounterBatchResult(counts) { ExceededIndex = exceeded };

        return new ConsulTallyResult<CounterBatchResult> { Result = result };
    }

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
            reads[position] = Store.Server.ReadAsync(path, read, cancellationToken).AsTask();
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

    private async ValueTask<bool> WriteCountersAsync(
        List<ConsulCounterWrite> written,
        long now,
        ConsulTxnKv? turnGuard,
        CancellationToken cancellationToken
    )
    {
        // The checks come first, the turn's and then a check per counter, then the writes and an expiry entry for each
        // counter the transaction creates or replaces, then the keyspace's registration once.
        var operations = new List<ConsulTxnKv>((written.Count * OperationsPerCounter) + 2);
        if (turnGuard is not null)
        {
            operations.Add(turnGuard);
        }

        foreach (var counter in written)
        {
            var guard = Guard(counter);
            operations.Add(guard);
        }

        var keyspacePath = Store.Keys.ForKeyspace(written[0].Key.Keyspace);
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
            Store.Expiry.AddEntry(operations, expiring);
            expires = true;
        }

        if (expires)
        {
            Store.Expiry.AddRegistration(operations, keyspacePath);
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

    private static ConsulTxnKv Guard(ConsulCounterWrite counter)
    {
        if (counter.Stored is not { } stored)
        {
            return ConsulOperations.CheckNotExists(counter.Path);
        }

        return ConsulOperations.Guard(counter.Path, stored, counter.Live);
    }
}
