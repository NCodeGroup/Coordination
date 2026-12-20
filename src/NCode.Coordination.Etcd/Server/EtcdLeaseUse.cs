// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// Tells whether a write names a lease, so that etcd's 404 to it means that the lease is gone.
/// </summary>
// ADR-1047 rule 5.
internal static class EtcdLeaseUse
{
    /// <summary>
    /// Tells whether a put attaches its key to a lease.
    /// </summary>
    /// <param name="request">The put.</param>
    /// <returns>True when the lease of the put is not 0.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    public static bool Names(EtcdPutRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return request.Lease != 0;
    }

    /// <summary>
    /// Tells whether a transaction holds a put that attaches its key to a lease, in either branch or in a nested
    /// transaction.
    /// </summary>
    /// <param name="request">The transaction.</param>
    /// <returns>True when a put of the transaction names a lease.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    public static bool Names(EtcdTxnRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return Names(request.Success) || Names(request.Failure);
    }

    /// <summary>
    /// Tells whether the operations of a branch hold a put that attaches its key to a lease.
    /// </summary>
    /// <param name="operations">The operations, or null for a branch with none.</param>
    /// <returns>True when a put of the branch, or of a transaction nested in it, names a lease.</returns>
    private static bool Names(EtcdRequestOp[]? operations)
    {
        if (operations is null)
        {
            return false;
        }

        foreach (var operation in operations)
        {
            if (operation.RequestPut is { Lease: not 0 })
            {
                return true;
            }

            if (operation.RequestTxn is { } txn && Names(txn))
            {
                return true;
            }
        }

        return false;
    }
}
