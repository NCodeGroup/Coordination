// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Ownership;

/// <summary>
/// The semaphores of the Consul provider: a key under the resource holds the capacity, and each grant is the key of
/// its slot under the resource, which holds the grant's owner token and which the grant's session locks or whose flags
/// hold the grant's deadline; the index at which Consul created the key is the grant's fencing token.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <param name="tokens">The source of the owner tokens.</param>
/// <exception cref="ArgumentNullException">The store or the source of the tokens is null.</exception>
// ADR-1013 rules 3 and 5, ADR-1040 rules 2 to 4 and 9, and ADR-1042 rules 3, 4 and 6.
internal sealed class ConsulSemaphoreService(ConsulStore store, IConsulTokens tokens)
    : ISemaphoreService
{
    /// <summary>
    /// Gets the message of the failure when a capacity is out of its range.
    /// </summary>
    public static string CapacityMessage { get; } =
        string.Create(
            CultureInfo.InvariantCulture,
            $"A semaphore's capacity is from 1 to {CoordinationLimits.MaxSemaphoreCapacity:N0}."
        );

    /// <summary>
    /// Gets what the services of the primitives share.
    /// </summary>
    private ConsulStore Store { get; } = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>
    /// Gets the source of the owner tokens.
    /// </summary>
    private IConsulTokens Tokens { get; } =
        tokens ?? throw new ArgumentNullException(nameof(tokens));

    /// <summary>
    /// Gets what creates, renews and releases the keys of the grants.
    /// </summary>
    private ConsulGrantor Grantor { get; } = new(store);

    /// <summary>
    /// Gets what waits until a resource is released.
    /// </summary>
    private ConsulReleaseWait Releases { get; } = new(store);

    /// <summary>
    /// Gets the seam that sends the requests to Consul.
    /// </summary>
    private ConsulServer Server => Store.Server;

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    private ConsulKeys Keys => Store.Keys;

    /// <summary>
    /// Gets the clock that the deadlines are measured on.
    /// </summary>
    private TimeProvider Time => Store.Time;

    /// <summary>
    /// Gets the loop that repeats an attempt that another writer's change stopped.
    /// </summary>
    private ConsulConflicts Conflicts => Store.Conflicts;

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the key of the capacity and every slot in one consistent recursive read. A capacity that
    /// differs while a slot is live is a capacity conflict, a live slot that the terms' session locks is its grant, and
    /// a live slot below the capacity in each is full. Otherwise one transaction creates the lowest free slot, or
    /// replaces it by its index when it is past its deadline, while the key of the capacity is as the read found it,
    /// and writes that key again, so an acquire that another changed the capacity or a slot for since its read fails
    /// and repeats; the slot is locked by the terms' session after a check that the session holds its marker key, or
    /// holds the deadline of the terms' time to live, with its expiry entry and the keyspace's registration.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The capacity is below 1 or above <see cref="CoordinationLimits.MaxSemaphoreCapacity"/>.
    /// </exception>
    public async ValueTask<SemaphoreAcquireResult> TryAcquireAsync(
        CoordinationKey resource,
        int capacity,
        LeaseTerms terms,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(resource);
        if (capacity is < 1 or > CoordinationLimits.MaxSemaphoreCapacity)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), capacity, CapacityMessage);
        }

        ArgumentNullException.ThrowIfNull(terms);
        ConsulCall.Check(options, cancellationToken);

        var owner = Tokens.NextOwnerToken();
        var write = Grantor.Prepare(resource, terms, owner);
        if (write is null)
        {
            return SemaphoreAcquireResult.SessionEnded;
        }

        return await Conflicts
            .RunAsync(token => AcquireOnceAsync(write, capacity, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the slot's key consistently, and when it holds the grant, one transaction writes the new
    /// deadline while the key is as the read found it, with its expiry entry and the keyspace's registration.
    /// </remarks>
    public async ValueTask<bool> RenewAsync(
        SemaphoreGrant grant,
        TimeToLive timeToLive,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(grant);
        ArgumentNullException.ThrowIfNull(timeToLive);
        ConsulGrantor.CheckRenewable(grant.Terms, nameof(grant));
        ConsulCall.Check(options, cancellationToken);

        var held = HeldOf(grant);

        return await Grantor.RenewAsync(held, timeToLive, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the slot's key consistently, and when it holds the grant, one transaction deletes the key
    /// after a check of the index the read found.
    /// </remarks>
    public async ValueTask<bool> ReleaseAsync(
        SemaphoreGrant grant,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(grant);
        ConsulCall.Check(options, cancellationToken);

        var held = HeldOf(grant);

        return await Grantor.ReleaseAsync(held, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The wait reads the key of the capacity and every slot in one consistent recursive read, then in blocking reads
    /// from each answer's index until fewer live slots than the capacity hold the semaphore, and reads them again
    /// consistently once the earliest deadline of a slot with a time to live has passed on the provider's clock.
    /// </remarks>
    public async ValueTask WaitForReleaseAsync(
        CoordinationKey resource,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(resource);
        ConsulCall.Check(options, cancellationToken);

        var ownKeys = Keys.ForOwnKeys(resource, ConsulKeys.Semaphores);

        await Releases
            .WaitForKeysAsync(
                ownKeys,
                (found, now) => ConsulSemaphoreRead.Of(found, ownKeys, now).HeldUntil(),
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Makes one attempt to acquire a slot of a semaphore.
    /// </summary>
    /// <param name="write">The grant.</param>
    /// <param name="capacity">The capacity that the caller names.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the attempt decided, and the result.</returns>
    /// <exception cref="CoordinationException">
    /// A request failed, Consul refused a write, or a key isn't one the provider wrote.
    /// </exception>
    private async ValueTask<(bool Done, SemaphoreAcquireResult Result)> AcquireOnceAsync(
        ConsulGrantWrite write,
        int capacity,
        CancellationToken cancellationToken
    )
    {
        var resource = write.Resource;
        var ownKeys = Keys.ForOwnKeys(resource, ConsulKeys.Semaphores);
        var now = ConsulDeadline.Now(Time);
        var consistent = new ConsulRead { Recurse = true, Consistent = true };
        var found = await Server
            .ReadAsync(ownKeys, consistent, cancellationToken)
            .ConfigureAwait(false);
        var read = ConsulSemaphoreRead.Of(found, ownKeys, now);
        if (read.LiveCount > 0 && read.Capacity != capacity)
        {
            return (true, SemaphoreAcquireResult.CapacityConflict);
        }

        var terms = write.Terms;
        if (terms.IsBoundToSession && read.HeldBy(terms.Session.Value) is { } held)
        {
            var (token, owner) = ConsulGrants.ReadGrant(held.Entry);
            var existing = new SemaphoreGrant(resource, held.Slot, token, owner, terms);

            return (true, SemaphoreAcquireResult.Acquired(existing));
        }

        if (read.LowestFree(capacity) is not { } free)
        {
            return (true, SemaphoreAcquireResult.Full);
        }

        // Each acquire writes the key of the capacity again behind a check of its index, so an acquire that changes
        // the capacity fails when another created a slot since its read, and the other way round.
        var (check, capacityWrite) = CapacityOperations(resource, read.CapacityKey, capacity);
        var name = ConsulSemaphoreRead.SlotName(free);
        var path = Keys.ForOwnKey(resource, ConsulKeys.Semaphores, name);
        var expired = read.ExpiredAt(free);
        var attempt = new ConsulGrantAttempt
        {
            Path = path,
            Now = now,
            Stored = expired,
            Checks = [check],
            Writes = [capacityWrite],
        };
        var (done, status, created) = await Grantor
            .CreateAsync(write, attempt, cancellationToken)
            .ConfigureAwait(false);
        if (created is not null)
        {
            var grant = new SemaphoreGrant(resource, free, created, write.Owner, terms);

            return (true, SemaphoreAcquireResult.Acquired(grant));
        }

        // A lock that Consul refused, such as within a lock delay, leaves the semaphore full for this caller.
        var result =
            status == LeaseAcquireStatus.SessionEnded
                ? SemaphoreAcquireResult.SessionEnded
                : SemaphoreAcquireResult.Full;

        return (done, result);
    }

    /// <summary>
    /// Makes the check of the key of a semaphore's capacity, which holds while the key is as a read found it, and the
    /// write of the key with the capacity that the caller names.
    /// </summary>
    /// <param name="resource">The key of the semaphore.</param>
    /// <param name="stored">The key of the capacity as the read found it, or null when it was absent.</param>
    /// <param name="capacity">The capacity that the caller names.</param>
    /// <returns>The check and the write.</returns>
    private (ConsulTxnKv Check, ConsulTxnKv Write) CapacityOperations(
        CoordinationKey resource,
        ConsulKvEntry? stored,
        int capacity
    )
    {
        var path = Keys.ForOwnKey(
            resource,
            ConsulKeys.Semaphores,
            ConsulSemaphoreRead.CapacityName
        );
        var check = ConsulOperations.Unchanged(path, stored);
        var value = ConsulStates.WriteCount(resource, capacity);
        var write = ConsulOperations.Set(path, value, 0);

        return (check, write);
    }

    /// <summary>
    /// Returns the grant that a caller holds, with the path of its slot's key.
    /// </summary>
    /// <param name="grant">The grant.</param>
    /// <returns>The grant, with the path of its slot's key.</returns>
    private ConsulHeldGrant HeldOf(SemaphoreGrant grant)
    {
        var name = ConsulSemaphoreRead.SlotName(grant.Slot);
        var path = Keys.ForOwnKey(grant.Resource, ConsulKeys.Semaphores, name);

        return new ConsulHeldGrant
        {
            Resource = grant.Resource,
            Path = path,
            Token = grant.FencingToken,
            Owner = grant.Owner,
        };
    }
}
