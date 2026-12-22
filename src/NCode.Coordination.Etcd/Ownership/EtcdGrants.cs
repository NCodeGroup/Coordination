// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Records;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Sessions;
using NCode.Coordination.Etcd.Values;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Ownership;

/// <summary>
/// Creates, renews and releases the keys of grants: a grant creates its key, whose creation revision is its fencing
/// token, and renewing or releasing it reads the key, checks the owner token and the fencing token, and writes on the
/// modification revision it read.
/// </summary>
/// <param name="server">The seam to etcd.</param>
/// <param name="leases">The lease layer over the seam.</param>
/// <param name="keys">The key encoding under the provider's prefix.</param>
/// <param name="conflicts">The loop that repeats an attempt that another writer's change stopped.</param>
/// <exception cref="ArgumentNullException">The server, the leases, the keys or the conflicts are null.</exception>
// ADR-1013 rule 3, ADR-1048 rules 2 and 4, and ADR-1050 rules 3 and 4.
internal sealed class EtcdGrants(
    EtcdServer server,
    EtcdLeases leases,
    EtcdKeys keys,
    EtcdConflicts conflicts
)
{
    /// <summary>
    /// Reads the revision at which a transaction created a grant's key.
    /// </summary>
    /// <param name="response">The answer of the transaction.</param>
    /// <returns>The result of an attempt that created the key.</returns>
    /// <exception cref="CoordinationException">The answer holds no revision, which is unavailable.</exception>
    private static EtcdGrantAttempt Created(EtcdTxnResponse response)
    {
        var revision = EtcdRecordRequests.RevisionOf(response.Header, true);

        return new EtcdGrantAttempt(EtcdGrantOutcome.Created, revision.Value, null);
    }

    /// <summary>
    /// Reads the key of the grant that holds a key from the range of a failed transaction.
    /// </summary>
    /// <param name="range">The range of the grant's key.</param>
    /// <returns>The holder's key.</returns>
    /// <exception cref="CoordinationException">The range holds no key, which is unavailable.</exception>
    private static EtcdKeyValue HolderOf(EtcdRangeResponse range)
    {
        if (range.Kvs is [var holder])
        {
            return holder;
        }

        var inner = new JsonException(EtcdRecordRequests.NoFailureRangeMessage);
        throw EtcdFailures.Lost(inner, false);
    }

    /// <summary>
    /// Reads the time to live of terms that bind a grant to no session.
    /// </summary>
    /// <param name="terms">The terms.</param>
    /// <param name="parameterName">The name of the parameter that holds the terms.</param>
    /// <returns>The time to live.</returns>
    /// <exception cref="ArgumentException">The terms hold neither a session nor a time to live.</exception>
    private static TimeToLive TimeToLiveOf(LeaseTerms terms, string parameterName) =>
        terms.TimeToLive
        ?? throw new ArgumentException(
            "The terms bind the grant to neither a session nor a time to live.",
            parameterName
        );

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

    /// <summary>
    /// Gets the loop that repeats an attempt that another writer's change stopped.
    /// </summary>
    private EtcdConflicts Conflicts { get; } =
        conflicts ?? throw new ArgumentNullException(nameof(conflicts));

    /// <summary>
    /// Creates a grant's key unless it exists, in one transaction: with the session's lease, only while the session's
    /// marker key is present, or with a pooled lease of the time to live.
    /// </summary>
    /// <param name="grant">The grant to create.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>
    /// Created with the revision of the transaction; held, with the holder's key, by the same session or another
    /// holder; or session ended.
    /// </returns>
    /// <exception cref="ArgumentNullException">The grant is null.</exception>
    /// <exception cref="CoordinationException">A request failed.</exception>
    public async ValueTask<EtcdGrantAttempt> CreateAsync(
        EtcdNewGrant grant,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(grant);

        if (grant.Terms.Session is { } session)
        {
            return await CreateBoundAsync(grant, session, cancellationToken).ConfigureAwait(false);
        }

        var timeToLive = TimeToLiveOf(grant.Terms, nameof(grant));

        return await Leases
            .AttachAsync(
                timeToLive,
                (lease, token) => CreateWithLeaseAsync(grant, lease, token),
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Renews a grant with a time to live: while the caller still holds it, puts its key again, with the same value,
    /// on a pooled lease of the time to live, which keeps the key's creation revision.
    /// </summary>
    /// <param name="held">The grant.</param>
    /// <param name="timeToLive">The time to live from the renewal.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>True when the grant was renewed; false when it no longer holds.</returns>
    /// <exception cref="ArgumentNullException">The grant or the time to live is null.</exception>
    /// <exception cref="CoordinationException">
    /// A request failed, or other writers changed the key before each attempt could write.
    /// </exception>
    public async ValueTask<bool> RenewAsync(
        EtcdHeldGrant held,
        TimeToLive timeToLive,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(timeToLive);

        return await Conflicts
            .RunAsync(token => RenewOnceAsync(held, timeToLive, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Releases a grant: while the caller still holds it, deletes its key.
    /// </summary>
    /// <param name="held">The grant.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>True when the grant was released; false when it no longer held.</returns>
    /// <exception cref="ArgumentNullException">The grant is null.</exception>
    /// <exception cref="CoordinationException">
    /// A request failed, or other writers changed the key before each attempt could write.
    /// </exception>
    public async ValueTask<bool> ReleaseAsync(
        EtcdHeldGrant held,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(held);

        return await Conflicts
            .RunAsync(token => ReleaseOnceAsync(held, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Acquires the lowest free slot of a semaphore: reads every slot in one range, then creates the slot's key in a
    /// transaction that holds only while no slot changed since the read, with the session's lease while the session's
    /// marker key is present, or with a pooled lease of the time to live, and tries again when a slot changed.
    /// </summary>
    /// <param name="request">The request for a slot.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>
    /// Acquired, with the same session's slot when it holds one; full; capacity conflict; or session ended.
    /// </returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    /// <exception cref="CoordinationException">
    /// A request failed, a slot holds a value the provider didn't write, or other writers changed the slots each time.
    /// </exception>
    public async ValueTask<SemaphoreAcquireResult> AcquireSlotAsync(
        EtcdSlotRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        return await Conflicts
            .RunAsync(token => AcquireSlotOnceAsync(request, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Reads whether every slot of a semaphore is held: it holds as many slots as its holders' capacity. One range
    /// returns the count of the held slots and the first slot alone, whose value holds the capacity.
    /// </summary>
    /// <param name="resource">The semaphore.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The revision of the read when every slot is held, or null when a slot is free.</returns>
    /// <exception cref="ArgumentNullException">The semaphore is null.</exception>
    /// <exception cref="CoordinationException">
    /// The request failed, its answer holds no revision, or a slot holds a value the provider didn't write.
    /// </exception>
    public async ValueTask<long?> ReadFullRevisionAsync(
        CoordinationKey resource,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(resource);

        var (start, end) = SlotRange(resource);
        var request = new EtcdRangeRequest
        {
            Key = start,
            RangeEnd = end,
            Limit = 1,
        };
        var response = await Server.RangeAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.Kvs is not [var first, ..])
        {
            return null;
        }

        var state = EtcdStates.Read(first.Value);
        var (_, capacity) = EtcdStates.ReadSlot(state);
        if (response.Count < capacity)
        {
            return null;
        }

        var revision = EtcdRecordRequests.RevisionOf(response.Header, false);
        return revision.Value;
    }

    /// <summary>
    /// Names the range of a semaphore's slots: every key under the semaphore's name, which the read of its slots, the
    /// acquire of a slot and the wait for a free slot each cover.
    /// </summary>
    /// <param name="resource">The semaphore.</param>
    /// <returns>The first key of the range, and its end, exclusive.</returns>
    /// <exception cref="ArgumentNullException">The semaphore is null.</exception>
    public (byte[] Start, byte[] End) SlotRange(CoordinationKey resource)
    {
        ArgumentNullException.ThrowIfNull(resource);

        var start = Keys.ForOwnKeys(resource, EtcdKeys.Semaphores);
        var end = EtcdKeys.RangeEnd(start);

        return (start, end);
    }

    /// <summary>
    /// Reads a grant's key.
    /// </summary>
    /// <param name="name">The etcd key.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The key, or null when it is absent.</returns>
    /// <exception cref="ArgumentNullException">The name is null.</exception>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public async ValueTask<EtcdKeyValue?> ReadAsync(
        byte[] name,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(name);

        var request = new EtcdRangeRequest { Key = name };
        var response = await Server.RangeAsync(request, cancellationToken).ConfigureAwait(false);

        return response.Kvs is [var holder] ? holder : null;
    }

    /// <summary>
    /// Creates a grant's key with a session's lease, only while the session's marker key is present.
    /// </summary>
    /// <param name="grant">The grant to create.</param>
    /// <param name="session">The session that the grant is bound to.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Created, held by the same session or another holder, or session ended.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    private async ValueTask<EtcdGrantAttempt> CreateBoundAsync(
        EtcdNewGrant grant,
        SessionId session,
        CancellationToken cancellationToken
    )
    {
        var keyspace = grant.Resource.Keyspace;
        if (!EtcdSessionIds.TryParse(session, keyspace, out var lease))
        {
            return EtcdGrantAttempt.SessionEnded;
        }

        var marker = Keys.ForSession(keyspace, session.Value);
        var request = new EtcdTxnRequest
        {
            Compare = [EtcdCompares.Present(marker), EtcdCompares.Absent(grant.Name)],
            Success = [EtcdRecordRequests.Put(grant.Name, grant.Value, lease)],
            Failure = [EtcdRecordRequests.Range(marker), EtcdRecordRequests.Range(grant.Name)],
        };

        var response = await Server.TxnBoundAsync(request, cancellationToken).ConfigureAwait(false);
        if (response is null)
        {
            return EtcdGrantAttempt.SessionEnded;
        }

        if (response.Succeeded)
        {
            return Created(response);
        }

        var ranges = EtcdRecordRequests.FailureRangesOf(response, 2);
        if (ranges[0].Kvs.Length == 0)
        {
            return EtcdGrantAttempt.SessionEnded;
        }

        var holder = HolderOf(ranges[1]);
        var outcome =
            holder.Lease == lease ? EtcdGrantOutcome.HeldBySession : EtcdGrantOutcome.Held;
        return new EtcdGrantAttempt(outcome, 0, holder);
    }

    /// <summary>
    /// Creates a grant's key with a lease of its time to live.
    /// </summary>
    /// <param name="grant">The grant to create.</param>
    /// <param name="lease">The ID of the lease that the key is attached to.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Created, or held by another holder.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    private async ValueTask<EtcdGrantAttempt> CreateWithLeaseAsync(
        EtcdNewGrant grant,
        long lease,
        CancellationToken cancellationToken
    )
    {
        var request = new EtcdTxnRequest
        {
            Compare = [EtcdCompares.Absent(grant.Name)],
            Success = [EtcdRecordRequests.Put(grant.Name, grant.Value, lease)],
            Failure = [EtcdRecordRequests.Range(grant.Name)],
        };

        var response = await Server.TxnAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.Succeeded)
        {
            return Created(response);
        }

        var range = EtcdRecordRequests.FailureRangeOf(response);
        var holder = HolderOf(range);
        return new EtcdGrantAttempt(EtcdGrantOutcome.Held, 0, holder);
    }

    /// <summary>
    /// Makes one attempt to acquire a slot of a semaphore.
    /// </summary>
    /// <param name="request">The request for a slot.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the attempt is done, and its result, which a repeated attempt ignores.</returns>
    /// <exception cref="CoordinationException">
    /// A request failed, or a slot holds a value the provider didn't write.
    /// </exception>
    private async ValueTask<(bool Done, SemaphoreAcquireResult Result)> AcquireSlotOnceAsync(
        EtcdSlotRequest request,
        CancellationToken cancellationToken
    )
    {
        var keyspace = request.Resource.Keyspace;
        var sessionLease = 0L;
        if (
            request.Terms.Session is { } session
            && !EtcdSessionIds.TryParse(session, keyspace, out sessionLease)
        )
        {
            return (true, SemaphoreAcquireResult.SessionEnded);
        }

        var (start, end) = SlotRange(request.Resource);
        var read = new EtcdRangeRequest { Key = start, RangeEnd = end };
        var slots = await Server.RangeAsync(read, cancellationToken).ConfigureAwait(false);
        var revision = EtcdRecordRequests.RevisionOf(slots.Header, false);

        var used = new bool[request.Capacity];
        foreach (var slot in slots.Kvs)
        {
            var state = EtcdStates.Read(slot.Value);
            var (index, capacity) = EtcdStates.ReadSlot(state);
            if (capacity != request.Capacity)
            {
                return (true, SemaphoreAcquireResult.CapacityConflict);
            }

            if (sessionLease != 0 && slot.Lease == sessionLease)
            {
                var owner = EtcdStates.ReadOwner(state);
                var fencingToken = new FencingToken(slot.CreateRevision);
                var held = new SemaphoreGrant(
                    request.Resource,
                    index,
                    fencingToken,
                    owner,
                    request.Terms
                );
                return (true, SemaphoreAcquireResult.Acquired(held));
            }

            used[index] = true;
        }

        var free = Array.IndexOf(used, false);
        if (free < 0)
        {
            return (true, SemaphoreAcquireResult.Full);
        }

        var unchanged = EtcdCompares.UnchangedSince(start, end, revision.Value);
        var chosen = new EtcdFreeSlot(free, unchanged, sessionLease);
        var created = await CreateSlotAsync(request, chosen, cancellationToken)
            .ConfigureAwait(false);
        return created is null ? (false, SemaphoreAcquireResult.Full) : (true, created);
    }

    /// <summary>
    /// Creates the key of a free slot of a semaphore in one transaction.
    /// </summary>
    /// <param name="request">The request for a slot.</param>
    /// <param name="free">The free slot, with its compare and the lease of the grant's session.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Acquired or session ended; null when a slot changed since the read.</returns>
    /// <exception cref="CoordinationException">A request failed.</exception>
    private async ValueTask<SemaphoreAcquireResult?> CreateSlotAsync(
        EtcdSlotRequest request,
        EtcdFreeSlot free,
        CancellationToken cancellationToken
    )
    {
        var (slot, unchanged, sessionLease) = free;
        var keyspace = request.Resource.Keyspace;
        var segment = KeySegment.FromInt64(slot);
        var name = Keys.ForOwnKey(request.Resource, EtcdKeys.Semaphores, segment);
        var segments = EtcdStates.SegmentsOf(request.Resource);
        var state = new EtcdState
        {
            Version = EtcdStates.CurrentVersion,
            Key = segments,
            Owner = request.Owner,
            Slot = slot,
            Capacity = request.Capacity,
        };
        var value = EtcdStates.Serialize(state);

        EtcdTxnResponse response;
        if (request.Terms.Session is { } session)
        {
            var marker = Keys.ForSession(keyspace, session.Value);
            var bound = new EtcdTxnRequest
            {
                Compare = [EtcdCompares.Present(marker), unchanged],
                Success = [EtcdRecordRequests.Put(name, value, sessionLease)],
                Failure = [EtcdRecordRequests.Range(marker)],
            };

            var sent = await Server.TxnBoundAsync(bound, cancellationToken).ConfigureAwait(false);
            if (sent is null)
            {
                return SemaphoreAcquireResult.SessionEnded;
            }

            response = sent;
            if (!response.Succeeded)
            {
                return EtcdRecordRequests.FailureRangeOf(response).Kvs.Length == 0
                    ? SemaphoreAcquireResult.SessionEnded
                    : null;
            }
        }
        else
        {
            var timeToLive = TimeToLiveOf(request.Terms, nameof(request));
            response = await Leases
                .AttachAsync(
                    timeToLive,
                    (lease, token) =>
                    {
                        var leased = new EtcdTxnRequest
                        {
                            Compare = [unchanged],
                            Success = [EtcdRecordRequests.Put(name, value, lease)],
                        };
                        return Server.TxnAsync(leased, token);
                    },
                    cancellationToken
                )
                .ConfigureAwait(false);

            if (!response.Succeeded)
            {
                return null;
            }
        }

        var revision = EtcdRecordRequests.RevisionOf(response.Header, true);
        var fencingToken = new FencingToken(revision.Value);
        var owner = new OwnerToken(request.Owner);
        var grant = new SemaphoreGrant(request.Resource, slot, fencingToken, owner, request.Terms);
        return SemaphoreAcquireResult.Acquired(grant);
    }

    /// <summary>
    /// Makes one attempt to renew a grant.
    /// </summary>
    /// <param name="held">The grant.</param>
    /// <param name="timeToLive">The time to live from the renewal.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the attempt is done, and whether it renewed the grant.</returns>
    /// <exception cref="CoordinationException">A request failed.</exception>
    private async ValueTask<(bool Done, bool Renewed)> RenewOnceAsync(
        EtcdHeldGrant held,
        TimeToLive timeToLive,
        CancellationToken cancellationToken
    )
    {
        var holder = await ReadHeldAsync(held, cancellationToken).ConfigureAwait(false);
        if (holder is not { } read)
        {
            return (true, false);
        }

        var (modRevision, value) = read;

        var renewed = await Leases
            .AttachAsync(
                timeToLive,
                async (lease, token) =>
                {
                    var request = new EtcdTxnRequest
                    {
                        Compare = [EtcdCompares.Unchanged(held.Name, modRevision)],
                        Success = [EtcdRecordRequests.Put(held.Name, value, lease)],
                    };
                    var response = await Server.TxnAsync(request, token).ConfigureAwait(false);
                    return response.Succeeded;
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        return (renewed, renewed);
    }

    /// <summary>
    /// Makes one attempt to release a grant.
    /// </summary>
    /// <param name="held">The grant.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the attempt is done, and whether it released the grant.</returns>
    /// <exception cref="CoordinationException">A request failed.</exception>
    private async ValueTask<(bool Done, bool Released)> ReleaseOnceAsync(
        EtcdHeldGrant held,
        CancellationToken cancellationToken
    )
    {
        var holder = await ReadHeldAsync(held, cancellationToken).ConfigureAwait(false);
        if (holder is not { } read)
        {
            return (true, false);
        }

        var modRevision = read.ModRevision;

        var request = new EtcdTxnRequest
        {
            Compare = [EtcdCompares.Unchanged(held.Name, modRevision)],
            Success = [EtcdRecordRequests.Delete(held.Name)],
        };
        var response = await Server.TxnAsync(request, cancellationToken).ConfigureAwait(false);

        return (response.Succeeded, response.Succeeded);
    }

    /// <summary>
    /// Reads a grant's key while the caller still holds the grant: the key's creation revision is the grant's fencing
    /// token and its value holds the grant's owner token.
    /// </summary>
    /// <param name="held">The grant.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The key's modification revision and value, or null when the grant no longer holds.</returns>
    /// <exception cref="CoordinationException">
    /// The request failed, or the key holds a value the provider didn't write.
    /// </exception>
    private async ValueTask<(long ModRevision, byte[] Value)?> ReadHeldAsync(
        EtcdHeldGrant held,
        CancellationToken cancellationToken
    )
    {
        var request = new EtcdRangeRequest { Key = held.Name };
        var response = await Server.RangeAsync(request, cancellationToken).ConfigureAwait(false);
        if (
            response.Kvs is not [{ Value: { } value } holder]
            || holder.CreateRevision != held.FencingToken.Value
        )
        {
            return null;
        }

        var state = EtcdStates.Read(value);
        var owner = EtcdStates.ReadOwner(state);
        return owner.Equals(held.Owner) ? (holder.ModRevision, value) : null;
    }
}
