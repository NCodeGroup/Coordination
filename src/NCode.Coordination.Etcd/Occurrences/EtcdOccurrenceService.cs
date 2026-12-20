// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Values;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Occurrences;

/// <summary>
/// The occurrences of the etcd provider: each is one key, attached to a lease that lasts its time to live.
/// </summary>
/// <param name="server">The seam to etcd.</param>
/// <param name="leases">The lease layer over the seam.</param>
/// <param name="keys">The key encoding under the provider's prefix.</param>
/// <exception cref="ArgumentNullException">The server, the leases or the keys are null.</exception>
// ADR-1015 rule 1 and ADR-1048 rule 1.
internal sealed class EtcdOccurrenceService(EtcdServer server, EtcdLeases leases, EtcdKeys keys)
    : IOccurrenceService
{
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

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one transaction that creates the key only when it is absent. It fails closed: a transaction
    /// that succeeded is recorded, one that didn't is a duplicate, and every failure throws.
    /// </remarks>
    public async ValueTask<OccurrenceStatus> TryRecordAsync(
        CoordinationKey key,
        TimeToLive timeToLive,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(timeToLive);
        EtcdCall.Check(options, cancellationToken);

        var name = Keys.ForKey(key, EtcdKeys.Occurrences);
        var value = EtcdStates.Write(key);

        var recorded = await Leases
            .AttachAsync(
                timeToLive,
                (lease, token) => RecordAsync(name, value, lease, token),
                cancellationToken
            )
            .ConfigureAwait(false);

        return recorded ? OccurrenceStatus.Recorded : OccurrenceStatus.Duplicate;
    }

    /// <summary>
    /// Creates the key of an occurrence on a lease, unless the key exists.
    /// </summary>
    /// <param name="name">The etcd key of the occurrence.</param>
    /// <param name="value">The value of the key.</param>
    /// <param name="lease">The ID of the lease that the key is attached to.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>True when the key was created; false when it exists.</returns>
    private async ValueTask<bool> RecordAsync(
        byte[] name,
        byte[] value,
        long lease,
        CancellationToken cancellationToken
    )
    {
        var put = new EtcdPutRequest
        {
            Key = name,
            Value = value,
            Lease = lease,
        };
        var request = new EtcdTxnRequest
        {
            Compare = [EtcdCompares.Absent(name)],
            Success = [new EtcdRequestOp { RequestPut = put }],
        };

        var response = await Server.TxnAsync(request, cancellationToken).ConfigureAwait(false);

        return response.Succeeded;
    }
}
