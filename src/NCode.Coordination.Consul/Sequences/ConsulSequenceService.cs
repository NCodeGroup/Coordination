// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Sequences;

/// <summary>
/// The sequences of the Consul provider: each is one key that holds the last number given and is never reset or
/// expired.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <exception cref="ArgumentNullException">The store is null.</exception>
// ADR-1015 rule 5 and ADR-1040 rules 2 to 4.
internal sealed class ConsulSequenceService(ConsulStore store) : ISequenceService
{
    /// <summary>
    /// The message of the failure when a sequence would pass the largest number it holds.
    /// </summary>
    public const string ExhaustedMessage = "The sequence would pass the largest number it holds.";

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
    /// Gets the loop that repeats an attempt that another writer's change stopped.
    /// </summary>
    private ConsulConflicts Conflicts => Store.Conflicts;

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the sequence and writes the next number in a transaction that holds only while no other
    /// writer changed the key, and repeats while one did.
    /// </remarks>
    public async ValueTask<long> NextAsync(
        CoordinationKey key,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ConsulCall.Check(options, cancellationToken);

        return await AddAsync(key, 1, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the sequence and writes the last number of the block in a transaction that holds only while
    /// no other writer changed the key, and repeats while one did.
    /// </remarks>
    public async ValueTask<SequenceBlock> ReserveAsync(
        CoordinationKey key,
        int count,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, CoordinationLimits.MaxSequenceBlock);
        ConsulCall.Check(options, cancellationToken);

        var last = await AddAsync(key, count, cancellationToken).ConfigureAwait(false);

        return new SequenceBlock(last - count + 1, count);
    }

    /// <summary>
    /// Adds an amount to a sequence, repeating the attempt while another writer's change stops it.
    /// </summary>
    /// <param name="key">The key of the sequence.</param>
    /// <param name="amount">The amount to add.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The value of the sequence after the addition.</returns>
    /// <exception cref="CoordinationException">
    /// A request failed, the value would pass <see cref="long.MaxValue"/>, or every attempt met a change by another
    /// writer.
    /// </exception>
    private async ValueTask<long> AddAsync(
        CoordinationKey key,
        long amount,
        CancellationToken cancellationToken
    )
    {
        var path = Keys.ForKey(key, ConsulKeys.Sequences);

        return await Conflicts
            .RunAsync(token => AddOnceAsync(key, path, amount, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Makes one attempt to add an amount to a sequence.
    /// </summary>
    /// <param name="key">The key of the sequence.</param>
    /// <param name="path">The path of the sequence's key.</param>
    /// <param name="amount">The amount to add.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the write held, and the value of the sequence after the addition.</returns>
    /// <exception cref="CoordinationException">
    /// A request failed, or the value would pass <see cref="long.MaxValue"/>.
    /// </exception>
    private async ValueTask<(bool Done, long Result)> AddOnceAsync(
        CoordinationKey key,
        string path,
        long amount,
        CancellationToken cancellationToken
    )
    {
        // The read only chooses the index that the transaction's check names, so it need not be consistent.
        var read = new ConsulRead();
        var found = await Server.ReadAsync(path, read, cancellationToken).ConfigureAwait(false);
        var stored = found.Entries.IsEmpty ? null : found.Entries[0];

        var last = stored is null ? 0 : ConsulStates.Read(stored.Value).Count;
        if (last > long.MaxValue - amount)
        {
            throw new CoordinationException(
                CoordinationErrorCodes.LimitExceeded,
                outcomeUnknown: false,
                ExhaustedMessage
            );
        }

        var sum = last + amount;
        var value = ConsulStates.WriteCount(key, sum);
        var check = ConsulOperations.Unchanged(path, stored);
        var write = ConsulOperations.Set(path, value, 0);
        ConsulTxnKv[] operations = [check, write];

        var failed = await Store
            .TransactAsync(operations, 1, cancellationToken)
            .ConfigureAwait(false);

        return (failed == ConsulStore.Applied, sum);
    }
}
