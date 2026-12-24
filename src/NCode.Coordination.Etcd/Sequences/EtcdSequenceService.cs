// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tallies;

namespace NCode.Coordination.Etcd.Sequences;

/// <summary>
/// The sequences of the etcd provider: each is one key that holds the last number given and is never reset or expired.
/// </summary>
/// <param name="tallies">The last numbers of the sequences, which every call goes through.</param>
/// <exception cref="ArgumentNullException">The tallies are null.</exception>
// ADR-1015 rule 5 and ADR-1060.
internal class EtcdSequenceService(EtcdTallies tallies) : ISequenceService
{
    /// <summary>
    /// The message of the failure when a sequence would pass the largest number it holds.
    /// </summary>
    public const string ExhaustedMessage = "The sequence would pass the largest number it holds.";

    /// <summary>
    /// Gets the kind of the sequences' tallies.
    /// </summary>
    public static EtcdTallyKind Kind { get; } = new(EtcdKeys.Sequences, ExhaustedMessage);

    /// <summary>
    /// Gets the last numbers of the sequences, which every call goes through.
    /// </summary>
    private EtcdTallies Tallies { get; } =
        tallies ?? throw new ArgumentNullException(nameof(tallies));

    /// <inheritdoc />
    /// <remarks>
    /// The operation writes the next number in a transaction that holds only while no other writer changed the key, and
    /// repeats while one did. The calls of this service for one sequence go together in one transaction, each with a
    /// number of its own.
    /// </remarks>
    public async ValueTask<long> NextAsync(
        CoordinationKey key,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        EtcdCall.Check(options, cancellationToken);

        return await AddAsync(key, 1, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation writes the last number of the block in a transaction that holds only while no other writer changed
    /// the key, and repeats while one did. The calls of this service for one sequence go together in one transaction,
    /// each with numbers of its own.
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
        EtcdCall.Check(options, cancellationToken);

        var last = await AddAsync(key, count, cancellationToken).ConfigureAwait(false);

        return new SequenceBlock(last - count + 1, count);
    }

    /// <summary>
    /// Adds an amount to a sequence.
    /// </summary>
    /// <param name="key">The key of the sequence.</param>
    /// <param name="amount">The amount to add.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The value of the sequence after the addition.</returns>
    /// <exception cref="CoordinationException">
    /// The request that carried the call failed, or the value would pass <see cref="long.MaxValue"/>.
    /// </exception>
    private async ValueTask<long> AddAsync(
        CoordinationKey key,
        long amount,
        CancellationToken cancellationToken
    )
    {
        EtcdTallyStep[] steps = [new EtcdTallyStep(key, amount, long.MaxValue, null)];
        var result = await Tallies.AddAsync(steps, cancellationToken).ConfigureAwait(false);

        return result.Counts[0];
    }
}
