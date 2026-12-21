// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Sessions;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Records;

/// <summary>
/// Serves records: each operation is one etcd request, and the store-wide revision of its answer is the record's. A
/// record bound to a session is attached to the session's lease, and its write holds only while the session's marker
/// key is present.
/// </summary>
/// <param name="server">The seam that sends the requests to etcd.</param>
/// <param name="leases">The leases that a write with a time to live attaches its key to.</param>
/// <param name="keys">The names of the etcd keys.</param>
// ADR-1014 rules 1 to 3, ADR-1048 rules 1 and 2, ADR-1049 rules 1 to 6 and 8, and ADR-1050 rule 3.
internal sealed class EtcdRecordService(EtcdServer server, EtcdLeases leases, EtcdKeys keys)
    : IRecordService
{
    /// <summary>
    /// The message of the failure of a write that binds a record to a session.
    /// </summary>
    public const string SessionsNotBuiltMessage =
        "The etcd provider doesn't bind a record to a session yet: its sessions story under https://github.com/NCodeGroup/Coordination/issues/35 hasn't landed.";

    /// <summary>
    /// The message of the failure of a continuation token that the provider's listing did not issue.
    /// </summary>
    public const string ForeignTokenMessage =
        "The continuation token was not issued by the etcd provider's listing of records.";

    /// <summary>
    /// Gets the seam that sends the requests to etcd.
    /// </summary>
    private EtcdServer Server { get; } = server;

    /// <summary>
    /// Gets the leases that a write with a time to live attaches its key to.
    /// </summary>
    private EtcdLeases Leases { get; } = leases;

    /// <summary>
    /// Gets the names of the etcd keys.
    /// </summary>
    private EtcdKeys Keys { get; } = keys;

    /// <summary>
    /// Refuses a lifetime that binds a record to a session, which the provider doesn't serve yet.
    /// </summary>
    /// <param name="lifetime">The lifetime of the record.</param>
    /// <exception cref="ArgumentNullException">The lifetime is null.</exception>
    /// <exception cref="CoordinationException">The lifetime is bound to a session, which is unsupported.</exception>
    public static void RefuseSession(RecordLifetime lifetime)
    {
        ArgumentNullException.ThrowIfNull(lifetime);

        if (lifetime.Session is not null)
        {
            throw new CoordinationException(
                CoordinationErrorCodes.Unsupported,
                false,
                SessionsNotBuiltMessage
            );
        }
    }

    /// <inheritdoc />
    public async ValueTask<RecordWriteResult> CreateAsync(
        CoordinationKey key,
        ReadOnlyMemory<byte> value,
        RecordLifetime lifetime,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(lifetime);
        EtcdCall.CheckValue(value, nameof(value));
        EtcdCall.Check(options, cancellationToken);

        var name = Keys.ForKey(key, EtcdKeys.Records);
        var envelope = EtcdRecordEnvelope.Write(key, value);
        if (lifetime.Session is { } session)
        {
            var bound = new EtcdBoundWrite(key, session, name, envelope);
            return await CreateBoundAsync(bound, cancellationToken).ConfigureAwait(false);
        }

        return await WithLeaseAsync(
                lifetime,
                async (lease, token) =>
                {
                    var request = new EtcdTxnRequest
                    {
                        Compare = [EtcdRecordRequests.Absent(name)],
                        Success = [EtcdRecordRequests.Put(name, envelope, lease)],
                    };
                    var response = await Server.TxnAsync(request, token).ConfigureAwait(false);
                    if (!response.Succeeded)
                    {
                        return RecordWriteResult.Conflict;
                    }

                    var writtenRevision = EtcdRecordRequests.RevisionOf(response.Header, true);
                    return RecordWriteResult.Written(writtenRevision);
                },
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<StoredRecord?> ReadAsync(
        CoordinationKey key,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        EtcdCall.Check(options, cancellationToken);

        var name = Keys.ForKey(key, EtcdKeys.Records);
        var request = new EtcdRangeRequest { Key = name };
        var response = await Server.RangeAsync(request, cancellationToken).ConfigureAwait(false);

        return response.Kvs.Length == 0
            ? null
            : EtcdRecordRequests.ReadRecord(key, response.Kvs[0], false);
    }

    /// <inheritdoc />
    public async ValueTask<RecordWriteResult> CompareAndSwapAsync(
        CoordinationKey key,
        Revision expected,
        ReadOnlyMemory<byte> value,
        RecordLifetime lifetime,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(lifetime);
        EtcdCall.CheckValue(value, nameof(value));
        EtcdCall.Check(options, cancellationToken);

        var name = Keys.ForKey(key, EtcdKeys.Records);
        var envelope = EtcdRecordEnvelope.Write(key, value);
        if (lifetime.Session is { } session)
        {
            var bound = new EtcdBoundWrite(key, session, name, envelope);
            return await SwapBoundAsync(bound, expected, cancellationToken).ConfigureAwait(false);
        }

        return await WithLeaseAsync(
                lifetime,
                async (lease, token) =>
                {
                    var request = new EtcdTxnRequest
                    {
                        Compare = [EtcdRecordRequests.RevisionEquals(name, expected.Value)],
                        Success = [EtcdRecordRequests.Put(name, envelope, lease)],
                        Failure = [EtcdRecordRequests.Range(name)],
                    };
                    var response = await Server.TxnAsync(request, token).ConfigureAwait(false);
                    if (response.Succeeded)
                    {
                        var writtenRevision = EtcdRecordRequests.RevisionOf(response.Header, true);
                        return RecordWriteResult.Written(writtenRevision);
                    }

                    return EtcdRecordRequests.FailureRangeOf(response).Kvs.Length == 0
                        ? RecordWriteResult.NotFound
                        : RecordWriteResult.Conflict;
                },
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<RecordDeleteStatus> CompareAndDeleteAsync(
        CoordinationKey key,
        Revision expected,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(expected);
        EtcdCall.Check(options, cancellationToken);

        var name = Keys.ForKey(key, EtcdKeys.Records);
        var request = new EtcdTxnRequest
        {
            Compare = [EtcdRecordRequests.RevisionEquals(name, expected.Value)],
            Success = [EtcdRecordRequests.Delete(name)],
            Failure = [EtcdRecordRequests.Range(name)],
        };
        var response = await Server.TxnAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.Succeeded)
        {
            return RecordDeleteStatus.Deleted;
        }

        return EtcdRecordRequests.FailureRangeOf(response).Kvs.Length == 0
            ? RecordDeleteStatus.NotFound
            : RecordDeleteStatus.Conflict;
    }

    /// <inheritdoc />
    public async ValueTask<StoredRecord?> TakeAsync(
        CoordinationKey key,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        EtcdCall.Check(options, cancellationToken);

        var name = Keys.ForKey(key, EtcdKeys.Records);
        var request = new EtcdDeleteRangeRequest { Key = name, PrevKv = true };
        var response = await Server
            .DeleteRangeAsync(request, cancellationToken)
            .ConfigureAwait(false);

        return response.PrevKvs.Length == 0
            ? null
            : EtcdRecordRequests.ReadRecord(key, response.PrevKvs[0], true);
    }

    /// <inheritdoc />
    public async ValueTask<RecordPage> ListAsync(
        CoordinationKey prefix,
        RecordPageRequest page,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(prefix);
        ArgumentNullException.ThrowIfNull(page);
        EtcdCall.Check(options, cancellationToken);

        // A prefix's partition depth doesn't narrow a listing, as CoordinationKey.IsPrefixOf says, so the range is that
        // of the prefix's name at depth 0, which holds the names of every depth of the prefix and of the keys below it.
        var unpartitioned = prefix with { PartitionDepth = 0 };
        var prefixKey = Keys.ForKey(unpartitioned, EtcdKeys.Records);
        byte[]? start = prefixKey;
        if (
            page.ContinuationToken is { } token
            && !EtcdRecordPages.TryStartAfter(prefixKey, token, out start)
        )
        {
            // A token is opaque and passed back unchanged, so one this listing didn't issue is an invalid argument,
            // which IRecordService answers with ArgumentException, as the other providers do, never a listing that
            // starts again from the prefix.
            throw new ArgumentException(ForeignTokenMessage, nameof(page));
        }

        var limit = EtcdRecordPages.LimitOf(page.Limit, Server.Settings.MaxResponseBytes);
        var request = new EtcdRangeRequest
        {
            Key = start,
            RangeEnd = EtcdKeys.RangeEnd(prefixKey),
            Limit = limit,
        };
        var response = await Server.RangeAsync(request, cancellationToken).ConfigureAwait(false);

        var records = new List<StoredRecord>(response.Kvs.Length);
        foreach (var keyValue in response.Kvs)
        {
            var listed = EtcdRecordRequests.ReadListed(prefix.Keyspace, prefixKey, keyValue);
            records.Add(listed);
        }

        var revision = EtcdRecordRequests.RevisionOf(response.Header, false);
        var lastKey = response.Kvs.Length == 0 ? null : response.Kvs[^1].Key;

        return new RecordPage(revision, records)
        {
            ContinuationToken =
                response.More && lastKey is not null
                    ? EtcdRecordPages.TokenAfter(prefixKey, lastKey)
                    : null,
        };
    }

    /// <summary>
    /// Creates a record bound to a session, in one transaction that holds only while the session's marker key is
    /// present and the record is absent.
    /// </summary>
    /// <param name="bound">The write.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Written, conflict when the record exists, or session ended.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    private async ValueTask<RecordWriteResult> CreateBoundAsync(
        EtcdBoundWrite bound,
        CancellationToken cancellationToken
    )
    {
        if (!EtcdSessionIds.TryParse(bound.Session, bound.Key.Keyspace, out var lease))
        {
            return RecordWriteResult.SessionEnded;
        }

        var marker = Keys.ForSession(bound.Key.Keyspace, bound.Session.Value);
        var request = new EtcdTxnRequest
        {
            Compare = [EtcdCompares.Present(marker), EtcdRecordRequests.Absent(bound.Name)],
            Success = [EtcdRecordRequests.Put(bound.Name, bound.Envelope, lease)],
            Failure = [EtcdRecordRequests.Range(marker)],
        };

        var response = await SendBoundAsync(request, cancellationToken).ConfigureAwait(false);
        if (response is null)
        {
            return RecordWriteResult.SessionEnded;
        }

        if (response.Succeeded)
        {
            var writtenRevision = EtcdRecordRequests.RevisionOf(response.Header, true);
            return RecordWriteResult.Written(writtenRevision);
        }

        return EtcdRecordRequests.FailureRangeOf(response).Kvs.Length == 0
            ? RecordWriteResult.SessionEnded
            : RecordWriteResult.Conflict;
    }

    /// <summary>
    /// Swaps a record on its revision and binds it to a session, in one transaction that holds only while the
    /// session's marker key is present and the record was last written at the revision.
    /// </summary>
    /// <param name="bound">The write.</param>
    /// <param name="expected">The revision that the record must have.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Written, session ended, not found when the record is absent, or conflict.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    private async ValueTask<RecordWriteResult> SwapBoundAsync(
        EtcdBoundWrite bound,
        Revision expected,
        CancellationToken cancellationToken
    )
    {
        if (!EtcdSessionIds.TryParse(bound.Session, bound.Key.Keyspace, out var lease))
        {
            return RecordWriteResult.SessionEnded;
        }

        var marker = Keys.ForSession(bound.Key.Keyspace, bound.Session.Value);
        var request = new EtcdTxnRequest
        {
            Compare =
            [
                EtcdCompares.Present(marker),
                EtcdRecordRequests.RevisionEquals(bound.Name, expected.Value),
            ],
            Success = [EtcdRecordRequests.Put(bound.Name, bound.Envelope, lease)],
            Failure = [EtcdRecordRequests.Range(marker), EtcdRecordRequests.Range(bound.Name)],
        };

        var response = await SendBoundAsync(request, cancellationToken).ConfigureAwait(false);
        if (response is null)
        {
            return RecordWriteResult.SessionEnded;
        }

        if (response.Succeeded)
        {
            var writtenRevision = EtcdRecordRequests.RevisionOf(response.Header, true);
            return RecordWriteResult.Written(writtenRevision);
        }

        var ranges = EtcdRecordRequests.FailureRangesOf(response, 2);
        if (ranges[0].Kvs.Length == 0)
        {
            return RecordWriteResult.SessionEnded;
        }

        return ranges[1].Kvs.Length == 0 ? RecordWriteResult.NotFound : RecordWriteResult.Conflict;
    }

    /// <summary>
    /// Sends a transaction that puts a key with a session's lease.
    /// </summary>
    /// <param name="request">The transaction.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The answer of etcd, or null when etcd answered that the session's lease is gone.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    private async ValueTask<EtcdTxnResponse?> SendBoundAsync(
        EtcdTxnRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await Server.TxnAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (EtcdLeaseNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Runs a write, attaching its key to a pooled lease when the lifetime has a time to live.
    /// </summary>
    /// <typeparam name="T">The type that the write returns.</typeparam>
    /// <param name="lifetime">The lifetime of the record.</param>
    /// <param name="write">The write, which takes the ID of the lease, or 0 for none.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>What the write returned.</returns>
    /// <exception cref="CoordinationException">The request to grant a lease or the write failed.</exception>
    private ValueTask<T> WithLeaseAsync<T>(
        RecordLifetime lifetime,
        Func<long, CancellationToken, ValueTask<T>> write,
        CancellationToken cancellationToken
    ) =>
        lifetime.TimeToLive is { } timeToLive
            ? Leases.AttachAsync(timeToLive, write, cancellationToken)
            : write(0, cancellationToken);
}
