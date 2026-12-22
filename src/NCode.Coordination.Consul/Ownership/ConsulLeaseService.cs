// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;

namespace NCode.Coordination.Consul.Ownership;

/// <summary>
/// The leases of the Consul provider: each grant is the resource's one key, which holds the grant's owner token and
/// which the grant's session locks or whose flags hold the grant's deadline; the index at which Consul created the
/// key is the grant's fencing token.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <param name="tokens">The source of the owner tokens.</param>
/// <exception cref="ArgumentNullException">The store or the source of the tokens is null.</exception>
// ADR-1013 rules 3 and 4, ADR-1040 rules 2 to 4 and ADR-1042 rules 3 to 5.
internal sealed class ConsulLeaseService(ConsulStore store, IConsulTokens tokens) : ILeaseService
{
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
    /// The operation reads the resource's key consistently. A live key is held, unless the terms' session locks it,
    /// which gets its grant back. Otherwise one transaction creates the key, or replaces one past its deadline by its
    /// index, with a new owner token, locked by the terms' session after a check that the session holds its marker
    /// key, or with the deadline of the terms' time to live, its expiry entry and the keyspace's registration. A
    /// session that has ended, or that the provider never issued in the resource's keyspace, is session ended, and a
    /// lock that Consul refuses, such as within a lock delay, is held.
    /// </remarks>
    public async ValueTask<LeaseAcquireResult> TryAcquireAsync(
        CoordinationKey resource,
        LeaseTerms terms,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(resource);
        ArgumentNullException.ThrowIfNull(terms);
        ConsulCall.Check(options, cancellationToken);

        var owner = Tokens.NextOwnerToken();
        var write = Grantor.Prepare(resource, terms, owner);
        if (write is null)
        {
            return LeaseAcquireResult.SessionEnded;
        }

        var path = Keys.ForKey(resource, ConsulKeys.Leases);

        return await Conflicts
            .RunAsync(token => AcquireOnceAsync(write, path, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the grant's key consistently, and when it holds the grant, one transaction writes the new
    /// deadline while the key is as the read found it, with its expiry entry and the keyspace's registration.
    /// </remarks>
    public async ValueTask<bool> RenewAsync(
        LeaseGrant grant,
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
    /// The operation reads the grant's key consistently, and when it holds the grant, one transaction deletes the key
    /// after a check of the index the read found.
    /// </remarks>
    public async ValueTask<bool> ReleaseAsync(
        LeaseGrant grant,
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
    /// The wait reads the resource's key consistently, then in blocking reads from each answer's index until the key
    /// is absent, and reads it again consistently once the deadline of a grant with a time to live has passed on the
    /// provider's clock.
    /// </remarks>
    public async ValueTask WaitForReleaseAsync(
        CoordinationKey resource,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(resource);
        ConsulCall.Check(options, cancellationToken);

        var path = Keys.ForKey(resource, ConsulKeys.Leases);

        await Releases.WaitForKeyAsync(path, HeldUntil, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads whether, and until when, a grant holds the resource that a read of its key found.
    /// </summary>
    /// <param name="found">What the read found.</param>
    /// <param name="now">The instant on the caller's clock, as Unix milliseconds.</param>
    /// <returns>
    /// Null when the key is absent or past its deadline, its deadline when it has one, and 0 when its session holds
    /// it.
    /// </returns>
    private static ulong? HeldUntil(ConsulKvRead found, long now)
    {
        if (found.Entries.IsEmpty)
        {
            return null;
        }

        var stored = found.Entries[0];

        return ConsulDeadline.IsPast(stored.Flags, now) ? null : stored.Flags;
    }

    /// <summary>
    /// Makes one attempt to acquire a lease.
    /// </summary>
    /// <param name="write">The grant.</param>
    /// <param name="path">The path of the resource's key.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the attempt decided, and the result.</returns>
    /// <exception cref="CoordinationException">
    /// A request failed, Consul refused a write, or a value isn't one the provider wrote.
    /// </exception>
    private async ValueTask<(bool Done, LeaseAcquireResult Result)> AcquireOnceAsync(
        ConsulGrantWrite write,
        string path,
        CancellationToken cancellationToken
    )
    {
        var now = ConsulDeadline.Now(Time);
        var stored = await Store.ReadKeyAsync(path, cancellationToken).ConfigureAwait(false);
        if (stored is not null && !ConsulDeadline.IsPast(stored.Flags, now))
        {
            // A live grant holds the resource: the session that holds it gets its grant back.
            var terms = write.Terms;
            if (
                !terms.IsBoundToSession
                || !string.Equals(stored.Session, terms.Session.Value, StringComparison.Ordinal)
            )
            {
                return (true, LeaseAcquireResult.Held);
            }

            var (token, owner) = ConsulGrants.ReadGrant(stored);
            var existing = new LeaseGrant(write.Resource, token, owner, terms);

            return (true, LeaseAcquireResult.Acquired(existing));
        }

        var attempt = new ConsulGrantAttempt
        {
            Path = path,
            Now = now,
            Stored = stored,
        };
        var (done, status, created) = await Grantor
            .CreateAsync(write, attempt, cancellationToken)
            .ConfigureAwait(false);
        if (created is not null)
        {
            var grant = new LeaseGrant(write.Resource, created, write.Owner, write.Terms);

            return (true, LeaseAcquireResult.Acquired(grant));
        }

        var result =
            status == LeaseAcquireStatus.SessionEnded
                ? LeaseAcquireResult.SessionEnded
                : LeaseAcquireResult.Held;

        return (done, result);
    }

    /// <summary>
    /// Returns the grant that a caller holds, with the path of its key.
    /// </summary>
    /// <param name="grant">The grant.</param>
    /// <returns>The grant, with the path of its key.</returns>
    private ConsulHeldGrant HeldOf(LeaseGrant grant)
    {
        var path = Keys.ForKey(grant.Resource, ConsulKeys.Leases);

        return new ConsulHeldGrant
        {
            Resource = grant.Resource,
            Path = path,
            Token = grant.FencingToken,
            Owner = grant.Owner,
        };
    }
}
