// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tallies;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Sequences;

/// <summary>
/// Writes the additions of a group of calls to sequences in one transaction: it reads each sequence once, gives each
/// call the numbers after those of the calls before it, and writes the last number of each sequence.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <param name="turns">The turns that an instance takes.</param>
/// <exception cref="ArgumentNullException">An argument is null.</exception>
// ADR-1064 rules 1 and 2, on ADR-1040 rules 2 to 4.
internal sealed class ConsulSequenceRunner(ConsulStore store, ConsulTurns turns)
    : ConsulTallyRunner<ConsulSequenceAdd, long>(store, turns, ConsulKeys.Sequences)
{
    /// <summary>
    /// The message of the failure when a sequence would pass the largest number it holds.
    /// </summary>
    public const string ExhaustedMessage = "The sequence would pass the largest number it holds.";

    /// <summary>
    /// The most sequences that one group writes: each takes a check and a write, and the transaction also holds a
    /// turn's check, which together stay within the 64 operations that Consul accepts.
    /// </summary>
    public const int MaxSequences = 20;

    /// <inheritdoc />
    protected override async ValueTask<ConsulTallyResult<long>[]?> TryAsync(
        IReadOnlyList<ConsulTallyCall<ConsulSequenceAdd, long>> calls,
        ConsulTxnKv? turnGuard,
        CancellationToken cancellationToken
    )
    {
        var sequences = new Dictionary<string, SequenceState>(MaxSequences, StringComparer.Ordinal);
        var order = new List<SequenceState>(MaxSequences);
        foreach (var call in calls)
        {
            var add = call.Input;
            if (!sequences.ContainsKey(add.Path))
            {
                var state = new SequenceState(add.Key, add.Path);
                sequences.Add(add.Path, state);
                order.Add(state);
            }
        }

        await ReadAsync(order, cancellationToken).ConfigureAwait(false);

        var results = new ConsulTallyResult<long>[calls.Count];
        for (var position = 0; position < calls.Count; position++)
        {
            var add = calls[position].Input;
            var state = sequences[add.Path];
            if (state.Last > long.MaxValue - add.Amount)
            {
                var error = new CoordinationException(
                    CoordinationErrorCodes.LimitExceeded,
                    outcomeUnknown: false,
                    ExhaustedMessage
                );
                results[position] = new ConsulTallyResult<long> { Error = error };
                continue;
            }

            state.Last += add.Amount;
            state.Changed = true;
            results[position] = new ConsulTallyResult<long> { Result = state.Last };
        }

        var operations = new List<ConsulTxnKv>((order.Count * 2) + 1);
        if (turnGuard is not null)
        {
            operations.Add(turnGuard);
        }

        var checks = operations.Count;
        foreach (var state in order)
        {
            if (state.Changed)
            {
                var check = ConsulOperations.Unchanged(state.Path, state.Stored);
                operations.Add(check);
            }
        }

        if (operations.Count == checks)
        {
            return results;
        }

        foreach (var state in order)
        {
            if (state.Changed)
            {
                var value = ConsulStates.WriteCount(state.Key, state.Last);
                var write = ConsulOperations.Set(state.Path, value, 0);
                operations.Add(write);
            }
        }

        var failed = await Store.TransactAsync(operations, cancellationToken).ConfigureAwait(false);

        return failed == ConsulStore.Applied ? results : null;
    }

    private async ValueTask ReadAsync(
        List<SequenceState> order,
        CancellationToken cancellationToken
    )
    {
        // The reads only choose the indexes that the transaction's checks name, so they need not be consistent.
        var read = new ConsulRead();
        var reads = new Task<ConsulKvRead>[order.Count];
        for (var position = 0; position < order.Count; position++)
        {
            var path = order[position].Path;
            reads[position] = Store.Server.ReadAsync(path, read, cancellationToken).AsTask();
        }

        var found = await Task.WhenAll(reads).ConfigureAwait(false);
        for (var position = 0; position < order.Count; position++)
        {
            var state = order[position];
            state.Stored = found[position].First;
            state.Last = ConsulStates.CountOf(state.Stored);
        }
    }

    private sealed class SequenceState(CoordinationKey key, string path)
    {
        public CoordinationKey Key { get; } = key;

        public string Path { get; } = path;

        public ConsulKvEntry? Stored { get; set; }

        public long Last { get; set; }

        public bool Changed { get; set; }
    }
}
