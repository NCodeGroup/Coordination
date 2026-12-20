// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Values;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Sequences;

/// <summary>
/// The sequences of the etcd provider: each is one key that holds the last number given and is never reset or expired.
/// </summary>
/// <param name="server">The seam to etcd.</param>
/// <param name="keys">The key encoding under the provider's prefix.</param>
/// <param name="conflicts">The loop that repeats an attempt that another writer's change stopped.</param>
/// <exception cref="ArgumentNullException">The server, the keys or the conflicts are null.</exception>
// ADR-1015 rule 5 and ADR-1048 rule 4.
internal sealed class EtcdSequenceService(EtcdServer server, EtcdKeys keys, EtcdConflicts conflicts)
    : ISequenceService
{
    /// <summary>
    /// The message of the failure when a sequence would pass the largest number it holds.
    /// </summary>
    public const string ExhaustedMessage = "The sequence would pass the largest number it holds.";

    /// <summary>
    /// Gets the seam to etcd.
    /// </summary>
    private EtcdServer Server { get; } = server ?? throw new ArgumentNullException(nameof(server));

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
        EtcdCall.Check(options, cancellationToken);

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
        EtcdCall.Check(options, cancellationToken);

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
    /// The request failed, the value would pass <see cref="long.MaxValue"/>, or every attempt met a change by another
    /// writer.
    /// </exception>
    private async ValueTask<long> AddAsync(
        CoordinationKey key,
        long amount,
        CancellationToken cancellationToken
    )
    {
        var name = Keys.ForKey(key, EtcdKeys.Sequences);

        return await Conflicts
            .RunAsync(token => AddOnceAsync(key, name, amount, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Makes one attempt to add an amount to a sequence.
    /// </summary>
    /// <param name="key">The key of the sequence.</param>
    /// <param name="name">The etcd key of the sequence.</param>
    /// <param name="amount">The amount to add.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the write held, and the value of the sequence after the addition.</returns>
    /// <exception cref="CoordinationException">
    /// The request failed, or the value would pass <see cref="long.MaxValue"/>.
    /// </exception>
    private async ValueTask<(bool Done, long Result)> AddOnceAsync(
        CoordinationKey key,
        byte[] name,
        long amount,
        CancellationToken cancellationToken
    )
    {
        var read = new EtcdRangeRequest { Key = name };
        var range = await Server.RangeAsync(read, cancellationToken).ConfigureAwait(false);
        var stored = range.Kvs.Length > 0 ? range.Kvs[0] : null;

        var last = stored is null ? 0 : EtcdStates.Read(stored.Value).Count;
        if (last > long.MaxValue - amount)
        {
            throw new CoordinationException(
                CoordinationErrorCodes.LimitExceeded,
                outcomeUnknown: false,
                ExhaustedMessage
            );
        }

        var sum = last + amount;
        var put = new EtcdPutRequest { Key = name, Value = EtcdStates.Write(key, sum) };
        var request = new EtcdTxnRequest
        {
            Compare =
            [
                stored is null
                    ? EtcdCompares.Absent(name)
                    : EtcdCompares.Unchanged(name, stored.ModRevision),
            ],
            Success = [new EtcdRequestOp { RequestPut = put }],
        };

        var response = await Server.TxnAsync(request, cancellationToken).ConfigureAwait(false);

        return (response.Succeeded, sum);
    }
}
