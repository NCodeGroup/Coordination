// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Records;

/// <summary>
/// Builds the conditions and the operations of the etcd requests that serve records, and reads their answers.
/// </summary>
// ADR-1048 rules 2 and 8.
internal static class EtcdRecordRequests
{
    /// <summary>
    /// The message of the failure of an answer without the revision of its header.
    /// </summary>
    public const string NoRevisionMessage =
        "The etcd server answered without the revision of its header.";

    /// <summary>
    /// The message of the failure of a failed transaction without the range of its failure branch.
    /// </summary>
    public const string NoFailureRangeMessage =
        "The etcd server answered a failed transaction without the range of its failure branch.";

    /// <summary>
    /// The message of the failure of a listing with a key outside the range that was asked for.
    /// </summary>
    public const string OutsideRangeMessage =
        "The etcd server listed a key outside the range that was asked for.";

    /// <summary>
    /// Creates the condition that holds when no key has the name.
    /// </summary>
    /// <param name="name">The etcd key.</param>
    /// <returns>The condition that compares the key's creation revision with 0.</returns>
    public static EtcdCompare Absent(byte[] name) =>
        new()
        {
            Result = EtcdCompare.Results.Equal,
            Target = EtcdCompare.Targets.Create,
            Key = name,
            CreateRevision = 0,
        };

    /// <summary>
    /// Creates the condition that holds when the key was last modified at a revision.
    /// </summary>
    /// <param name="name">The etcd key.</param>
    /// <param name="revision">The revision of the key's last modification.</param>
    /// <returns>The condition that compares the key's modification revision with the revision.</returns>
    public static EtcdCompare RevisionEquals(byte[] name, long revision) =>
        new()
        {
            Result = EtcdCompare.Results.Equal,
            Target = EtcdCompare.Targets.Mod,
            Key = name,
            ModRevision = revision,
        };

    /// <summary>
    /// Creates the condition that holds when the key holds an envelope.
    /// </summary>
    /// <param name="name">The etcd key.</param>
    /// <param name="envelope">The envelope the key must hold.</param>
    /// <returns>The condition that compares the key's value with the envelope.</returns>
    public static EtcdCompare ValueEquals(byte[] name, byte[] envelope) =>
        new()
        {
            Result = EtcdCompare.Results.Equal,
            Target = EtcdCompare.Targets.Value,
            Key = name,
            Value = envelope,
        };

    /// <summary>
    /// Creates the operation that writes an envelope.
    /// </summary>
    /// <param name="name">The etcd key.</param>
    /// <param name="envelope">The envelope to write.</param>
    /// <param name="lease">The lease to attach the key to, or 0 for none.</param>
    /// <returns>The put operation.</returns>
    public static EtcdRequestOp Put(byte[] name, byte[] envelope, long lease) =>
        new()
        {
            RequestPut = new EtcdPutRequest
            {
                Key = name,
                Value = envelope,
                Lease = lease,
            },
        };

    /// <summary>
    /// Creates the operation that deletes a key.
    /// </summary>
    /// <param name="name">The etcd key.</param>
    /// <returns>The delete operation.</returns>
    public static EtcdRequestOp Delete(byte[] name) =>
        new() { RequestDeleteRange = new EtcdDeleteRangeRequest { Key = name } };

    /// <summary>
    /// Creates the operation that reads a key.
    /// </summary>
    /// <param name="name">The etcd key.</param>
    /// <returns>The range operation.</returns>
    public static EtcdRequestOp Range(byte[] name) =>
        new() { RequestRange = new EtcdRangeRequest { Key = name } };

    /// <summary>
    /// Reads the store-wide revision from the header of an answer.
    /// </summary>
    /// <param name="header">The header of the answer.</param>
    /// <param name="write">True when the request writes, so it may have taken effect.</param>
    /// <returns>The revision.</returns>
    /// <exception cref="CoordinationException">The header holds no revision, which is unavailable.</exception>
    public static Revision RevisionOf(EtcdResponseHeader? header, bool write)
    {
        if (header is { Revision: > 0 })
        {
            return new Revision(header.Revision);
        }

        var inner = new JsonException(NoRevisionMessage);
        throw EtcdFailures.Lost(inner, write);
    }

    /// <summary>
    /// Reads the range of the failure branch from the answer of a failed transaction.
    /// </summary>
    /// <param name="response">The answer of the transaction.</param>
    /// <returns>The range.</returns>
    /// <exception cref="ArgumentNullException">The response is null.</exception>
    /// <exception cref="CoordinationException">The answer holds no range, which is unavailable.</exception>
    public static EtcdRangeResponse FailureRangeOf(EtcdTxnResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        if (response.Responses is [{ ResponseRange: { } range }])
        {
            return range;
        }

        var inner = new JsonException(NoFailureRangeMessage);
        throw EtcdFailures.Lost(inner, false);
    }

    /// <summary>
    /// Reads the ranges of the failure branch from the answer of a failed transaction whose failure branch holds only
    /// ranges.
    /// </summary>
    /// <param name="response">The answer of the transaction.</param>
    /// <param name="count">The number of ranges that the failure branch holds.</param>
    /// <returns>The ranges, in the order of the failure branch.</returns>
    /// <exception cref="ArgumentNullException">The response is null.</exception>
    /// <exception cref="CoordinationException">
    /// The answer holds another number of results, or a result that isn't a range, which is unavailable.
    /// </exception>
    public static EtcdRangeResponse[] FailureRangesOf(EtcdTxnResponse response, int count)
    {
        ArgumentNullException.ThrowIfNull(response);

        if (response.Responses.Length == count)
        {
            var ranges = new EtcdRangeResponse[count];
            var index = 0;
            foreach (var result in response.Responses)
            {
                if (result.ResponseRange is not { } range)
                {
                    break;
                }

                ranges[index++] = range;
            }

            if (index == count)
            {
                return ranges;
            }
        }

        var inner = new JsonException(NoFailureRangeMessage);
        throw EtcdFailures.Lost(inner, false);
    }

    /// <summary>
    /// Reads a record that etcd holds under the caller's key.
    /// </summary>
    /// <param name="key">The caller's key, which the record keeps with its partition depth.</param>
    /// <param name="keyValue">The key and the value that etcd holds.</param>
    /// <param name="write">True when the request writes, so it may have taken effect.</param>
    /// <returns>The record.</returns>
    /// <exception cref="ArgumentNullException">The key or the key and value is null.</exception>
    /// <exception cref="CoordinationException">The value is not a record envelope, which is unavailable.</exception>
    public static StoredRecord ReadRecord(CoordinationKey key, EtcdKeyValue keyValue, bool write)
    {
        try
        {
            return EtcdRecordEnvelope.Read(key, keyValue);
        }
        catch (FormatException exception)
        {
            throw EtcdFailures.Lost(exception, write);
        }
    }

    /// <summary>
    /// Reads a record from a listing, giving it the segments its envelope holds and the partition depth its etcd key
    /// names.
    /// </summary>
    /// <param name="keyspace">The keyspace the record belongs to.</param>
    /// <param name="prefixKey">The etcd key of the listing prefix, which every listed key starts with.</param>
    /// <param name="keyValue">The key and the value that etcd listed.</param>
    /// <returns>The record.</returns>
    /// <exception cref="ArgumentNullException">The keyspace, the prefix or the key and value is null.</exception>
    /// <exception cref="CoordinationException">
    /// The key is outside the prefix or the value is not a record envelope, which is unavailable.
    /// </exception>
    public static StoredRecord ReadListed(
        Keyspace keyspace,
        byte[] prefixKey,
        EtcdKeyValue keyValue
    )
    {
        ArgumentNullException.ThrowIfNull(prefixKey);
        ArgumentNullException.ThrowIfNull(keyValue);

        if (keyValue.Key is null || !keyValue.Key.AsSpan().StartsWith(prefixKey))
        {
            var inner = new JsonException(OutsideRangeMessage);
            throw EtcdFailures.Lost(inner, false);
        }

        try
        {
            return EtcdRecordEnvelope.Read(keyspace, keyValue);
        }
        catch (FormatException exception)
        {
            throw EtcdFailures.Lost(exception, false);
        }
    }
}
