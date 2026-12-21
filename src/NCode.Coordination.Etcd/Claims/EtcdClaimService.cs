// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Values;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Claims;

/// <summary>
/// The claims of the etcd provider: each claim is one key under the name, for the window's start, attached to a lease
/// that lasts its time to live.
/// </summary>
/// <param name="server">The seam to etcd.</param>
/// <param name="leases">The lease layer over the seam.</param>
/// <param name="keys">The key encoding under the provider's prefix.</param>
/// <exception cref="ArgumentNullException">The server, the leases or the keys are null.</exception>
// ADR-1013 rule 7, ADR-1015 rule 3 and ADR-1050 rule 9.
internal sealed class EtcdClaimService(EtcdServer server, EtcdLeases leases, EtcdKeys keys)
    : IClaimService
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
    /// The operation is one transaction that creates the window's key only while it is absent; etcd deletes the key
    /// when its time to live passes.
    /// </remarks>
    public async ValueTask<ClaimStatus> TryClaimAsync(
        CoordinationKey name,
        TimeWindow window,
        TimeToLive timeToLive,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(timeToLive);
        EtcdCall.Check(options, cancellationToken);

        var segment = window.Segment;
        var key = Keys.ForOwnKey(name, EtcdKeys.Claims, segment);
        var value = EtcdStates.Write(name);

        var claimed = await Leases
            .AttachAsync(
                timeToLive,
                (lease, token) => ClaimAsync(key, value, lease, token),
                cancellationToken
            )
            .ConfigureAwait(false);

        return claimed ? ClaimStatus.Claimed : ClaimStatus.Taken;
    }

    /// <summary>
    /// Creates the key of a window's claim on a lease, unless the key exists.
    /// </summary>
    /// <param name="key">The etcd key of the claim.</param>
    /// <param name="value">The value of the key.</param>
    /// <param name="lease">The ID of the lease that the key is attached to.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>True when the key was created; false when it exists.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    private async ValueTask<bool> ClaimAsync(
        byte[] key,
        byte[] value,
        long lease,
        CancellationToken cancellationToken
    )
    {
        var put = new EtcdPutRequest
        {
            Key = key,
            Value = value,
            Lease = lease,
        };
        var request = new EtcdTxnRequest
        {
            Compare = [EtcdCompares.Absent(key)],
            Success = [new EtcdRequestOp { RequestPut = put }],
        };

        var response = await Server.TxnAsync(request, cancellationToken).ConfigureAwait(false);

        return response.Succeeded;
    }
}
