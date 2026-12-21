// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Server;

namespace NCode.Coordination.Etcd.Ownership;

/// <summary>
/// The semaphores of the etcd provider: each held slot is a key under the semaphore's name, created with the grant's
/// owner token, the slot's index and the capacity, and attached to its session's lease or to a lease of its time to
/// live; the key's creation revision is the slot's fencing token.
/// </summary>
/// <param name="grants">The grants' keys.</param>
/// <param name="keys">The key encoding under the provider's prefix.</param>
/// <param name="tokens">The source of the grants' owner tokens.</param>
/// <param name="polling">The reads that a wait repeats until a slot is free.</param>
/// <exception cref="ArgumentNullException">The grants, the keys, the tokens or the polling is null.</exception>
// ADR-1013 rules 3 and 5, ADR-1048 rules 4 and 9, and ADR-1050 rules 4 and 6.
internal sealed class EtcdSemaphoreService(
    EtcdGrants grants,
    EtcdKeys keys,
    IEtcdTokens tokens,
    EtcdPolling polling
) : ISemaphoreService
{
    /// <summary>
    /// Gets the grants' keys.
    /// </summary>
    private EtcdGrants Grants { get; } = grants ?? throw new ArgumentNullException(nameof(grants));

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    private EtcdKeys Keys { get; } = keys ?? throw new ArgumentNullException(nameof(keys));

    /// <summary>
    /// Gets the source of the grants' owner tokens.
    /// </summary>
    private IEtcdTokens Tokens { get; } = tokens ?? throw new ArgumentNullException(nameof(tokens));

    /// <summary>
    /// Gets the reads that a wait repeats until a slot is free.
    /// </summary>
    private EtcdPolling Polling { get; } =
        polling ?? throw new ArgumentNullException(nameof(polling));

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads every slot in one range, then creates the lowest free slot in one transaction that holds
    /// only while no slot changed since the read, and tries again when one did.
    /// </remarks>
    public async ValueTask<SemaphoreAcquireResult> TryAcquireAsync(
        CoordinationKey resource,
        int capacity,
        LeaseTerms terms,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(resource);
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            capacity,
            CoordinationLimits.MaxSemaphoreCapacity
        );
        ArgumentNullException.ThrowIfNull(terms);
        EtcdCall.Check(options, cancellationToken);

        var owner = Tokens.NextOwnerToken();
        var request = new EtcdSlotRequest(resource, capacity, terms, owner);

        return await Grants.AcquireSlotAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the slot's key, then, while the grant still holds it, puts it again on a lease of the time
    /// to live in a transaction that holds only while no other writer changed it, and tries again when one did.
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
        EtcdCall.Check(options, cancellationToken);

        if (grant.Terms.IsBoundToSession)
        {
            throw new ArgumentException(EtcdLeaseService.BoundToSessionMessage, nameof(grant));
        }

        var held = Held(grant);
        return await Grants.RenewAsync(held, timeToLive, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the slot's key, then, while the grant still holds it, deletes it in a transaction that
    /// holds only while no other writer changed it, and tries again when one did.
    /// </remarks>
    public async ValueTask<bool> ReleaseAsync(
        SemaphoreGrant grant,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(grant);
        EtcdCall.Check(options, cancellationToken);

        var held = Held(grant);
        return await Grants.ReleaseAsync(held, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The wait reads the semaphore's slots at once and then every <see cref="EtcdPolling.Interval"/> until fewer
    /// slots are held than the holders' capacity.
    /// </remarks>
    public async ValueTask WaitForReleaseAsync(
        CoordinationKey resource,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(resource);
        EtcdCall.Check(options, cancellationToken);

        await Polling
            .UntilAsync(token => Grants.HasFreeSlotAsync(resource, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Names the key of a slot's grant and the tokens that its holder keeps.
    /// </summary>
    /// <param name="grant">The grant.</param>
    /// <returns>The held grant.</returns>
    private EtcdHeldGrant Held(SemaphoreGrant grant)
    {
        var segment = KeySegment.FromInt64(grant.Slot);
        var name = Keys.ForOwnKey(grant.Resource, EtcdKeys.Semaphores, segment);

        return new EtcdHeldGrant(name, grant.Owner, grant.FencingToken);
    }
}
