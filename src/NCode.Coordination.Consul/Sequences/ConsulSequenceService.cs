// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tallies;

namespace NCode.Coordination.Consul.Sequences;

/// <summary>
/// The sequences of the Consul provider: each is one key that holds the last number given and is never reset or
/// expired.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <param name="tallies">The front end that groups the additions of the provider's calls.</param>
/// <exception cref="ArgumentNullException">The store or the front end is null.</exception>
// ADR-1015 rule 5, ADR-1040 rules 2 to 4 and ADR-1064 rule 1.
internal class ConsulSequenceService(
    ConsulStore store,
    ConsulTallies<ConsulSequenceAdd, long> tallies
) : ISequenceService
{
    /// <summary>
    /// The message of the failure when a sequence would pass the largest number it holds.
    /// </summary>
    public const string ExhaustedMessage = ConsulSequenceRunner.ExhaustedMessage;

    /// <summary>
    /// Gets what the services of the primitives share.
    /// </summary>
    private ConsulStore Store { get; } = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    private ConsulKeys Keys => Store.Keys;

    /// <summary>
    /// Gets the front end that groups the additions of the provider's calls.
    /// </summary>
    private ConsulTallies<ConsulSequenceAdd, long> Tallies { get; } =
        tallies ?? throw new ArgumentNullException(nameof(tallies));

    /// <inheritdoc />
    /// <remarks>
    /// The operation shares a transaction with the calls of this provider that write the sequence at the same time: it
    /// reads the sequence and writes the last number in a transaction that holds only while no other writer changed
    /// the key, and repeats while one did.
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
    /// The operation shares a transaction with the calls of this provider that write the sequence at the same time: it
    /// reads the sequence and writes the last number of the block in a transaction that holds only while no other
    /// writer changed the key, and repeats while one did.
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

        var add = new ConsulSequenceAdd(key, path, amount);
        ConsulTallyTarget[] targets = [new ConsulTallyTarget(key, path)];

        return await Tallies.AddAsync(add, targets, cancellationToken).ConfigureAwait(false);
    }
}
