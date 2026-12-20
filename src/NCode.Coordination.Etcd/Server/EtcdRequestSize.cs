// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// Measures the bytes of keys and values a request to etcd carries, which etcd limits.
/// </summary>
// ADR-1048 rule 3.
internal static class EtcdRequestSize
{
    /// <summary>
    /// Measures a range request.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <returns>The bytes of its key and range end.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    public static long Of(EtcdRangeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return Length(request.Key) + Length(request.RangeEnd);
    }

    /// <summary>
    /// Measures a put request.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <returns>The bytes of its key and value.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    public static long Of(EtcdPutRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return Length(request.Key) + Length(request.Value);
    }

    /// <summary>
    /// Measures a delete request.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <returns>The bytes of its key and range end.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    public static long Of(EtcdDeleteRangeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return Length(request.Key) + Length(request.RangeEnd);
    }

    /// <summary>
    /// Measures a condition of a transaction.
    /// </summary>
    /// <param name="compare">The condition.</param>
    /// <returns>The bytes of its key, range end and value.</returns>
    /// <exception cref="ArgumentNullException">The condition is null.</exception>
    public static long Of(EtcdCompare compare)
    {
        ArgumentNullException.ThrowIfNull(compare);

        return Length(compare.Key) + Length(compare.RangeEnd) + Length(compare.Value);
    }

    /// <summary>
    /// Measures one operation of a transaction.
    /// </summary>
    /// <param name="operation">The operation.</param>
    /// <returns>The bytes of the request it holds, which is 0 when it holds none.</returns>
    /// <exception cref="ArgumentNullException">The operation is null.</exception>
    public static long Of(EtcdRequestOp operation)
    {
        ArgumentNullException.ThrowIfNull(operation);

        long total = 0;

        if (operation.RequestRange is { } range)
        {
            total += Of(range);
        }

        if (operation.RequestPut is { } put)
        {
            total += Of(put);
        }

        if (operation.RequestDeleteRange is { } delete)
        {
            total += Of(delete);
        }

        if (operation.RequestTxn is { } txn)
        {
            total += Of(txn);
        }

        return total;
    }

    /// <summary>
    /// Measures a transaction.
    /// </summary>
    /// <param name="request">The transaction.</param>
    /// <returns>
    /// The bytes of its conditions and of every operation of its success and failure branches, nested transactions
    /// included.
    /// </returns>
    /// <exception cref="ArgumentNullException">The transaction is null.</exception>
    public static long Of(EtcdTxnRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        long total = 0;

        if (request.Compare is { } compares)
        {
            foreach (var compare in compares)
            {
                total += Of(compare);
            }
        }

        if (request.Success is { } success)
        {
            foreach (var operation in success)
            {
                total += Of(operation);
            }
        }

        if (request.Failure is { } failure)
        {
            foreach (var operation in failure)
            {
                total += Of(operation);
            }
        }

        return total;
    }

    /// <summary>
    /// Measures bytes that may be absent.
    /// </summary>
    /// <param name="bytes">The bytes, or null.</param>
    /// <returns>The number of bytes, which is 0 for null.</returns>
    private static long Length(byte[]? bytes) => bytes?.Length ?? 0;
}
