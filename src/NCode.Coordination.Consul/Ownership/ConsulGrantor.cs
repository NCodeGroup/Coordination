// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Sessions;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Ownership;

/// <summary>
/// Creates, renews and releases the keys of grants, such as leases' and semaphore slots': a grant's key holds its
/// owner token, its session locks it or its flags hold its deadline, and the index at which Consul created it is the
/// grant's fencing token.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <exception cref="ArgumentNullException">The store is null.</exception>
// ADR-1013 rule 3, ADR-1040 rules 2 to 4 and ADR-1042 rules 3 and 4.
internal sealed class ConsulGrantor(ConsulStore store)
{
    /// <summary>
    /// The message of the failure when a grant bound to a session is renewed.
    /// </summary>
    public const string BoundRenewalMessage =
        "A grant bound to a session lives as its session does, so it is never renewed.";

    /// <summary>
    /// The most operations of a grant key's own in a transaction that creates it: the session's check, the key's
    /// check, the key's write, its expiry entry and the keyspace's registration.
    /// </summary>
    private const int GrantOperations = 5;

    /// <summary>
    /// The most operations of a transaction that renews a grant: the key's check, its write, its expiry entry and the
    /// keyspace's registration.
    /// </summary>
    private const int RenewOperations = 4;

    /// <summary>
    /// Gets what the services of the primitives share.
    /// </summary>
    private ConsulStore Store { get; } = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    private ConsulKeys Keys => Store.Keys;

    /// <summary>
    /// Gets the index that records the expiry of the keys that carry a deadline.
    /// </summary>
    private ConsulExpiryIndex Expiry => Store.Expiry;

    /// <summary>
    /// Gets the clock that the deadlines are measured on.
    /// </summary>
    private TimeProvider Time => Store.Time;

    /// <summary>
    /// Gets the loop that repeats an attempt that another writer's change stopped.
    /// </summary>
    private ConsulConflicts Conflicts => Store.Conflicts;

    /// <summary>
    /// Checks that a grant may be renewed, which a grant bound to a session never is.
    /// </summary>
    /// <param name="terms">The grant's terms.</param>
    /// <param name="paramName">The name of the parameter that holds the grant.</param>
    /// <exception cref="ArgumentNullException">The terms are null.</exception>
    /// <exception cref="ArgumentException">The terms bind the grant to a session.</exception>
    public static void CheckRenewable(LeaseTerms terms, string paramName)
    {
        ArgumentNullException.ThrowIfNull(terms);

        if (terms.IsBoundToSession)
        {
            throw new ArgumentException(BoundRenewalMessage, paramName);
        }
    }

    /// <summary>
    /// Prepares the grant that an operation makes.
    /// </summary>
    /// <param name="resource">The key of the resource that the grant holds.</param>
    /// <param name="terms">How long the grant lasts.</param>
    /// <param name="owner">The grant's owner token.</param>
    /// <returns>
    /// The grant, or null when the terms bind it to a session that the provider never issued in the resource's
    /// keyspace, which has ended.
    /// </returns>
    /// <exception cref="ArgumentNullException">The resource, the terms or the owner token is null.</exception>
    public ConsulGrantWrite? Prepare(CoordinationKey resource, LeaseTerms terms, OwnerToken owner)
    {
        ArgumentNullException.ThrowIfNull(resource);
        ArgumentNullException.ThrowIfNull(terms);
        ArgumentNullException.ThrowIfNull(owner);

        if (
            terms.IsBoundToSession
            && !ConsulSessionIds.TryParse(terms.Session, resource.Keyspace, out _)
        )
        {
            return null;
        }

        var keyspacePath = Keys.ForKeyspace(resource.Keyspace);
        var value = ConsulStates.WriteGrant(resource, owner);

        return new ConsulGrantWrite
        {
            Resource = resource,
            Terms = terms,
            Owner = owner,
            Value = value,
            KeyspacePath = keyspacePath,
        };
    }

    /// <summary>
    /// Sends the transaction of one attempt to create a grant's key: the check that the grant's session holds its
    /// marker, the attempt's checks, the key's check, the attempt's writes, and the key's write, a lock by the grant's
    /// session or a <c>set</c> with the grant's deadline, its expiry entry and the keyspace's registration.
    /// </summary>
    /// <param name="write">The grant.</param>
    /// <param name="attempt">The attempt.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>
    /// Whether the attempt decided, and its outcome: acquired, with the grant's fencing token, when Consul applied the
    /// transaction; held when Consul refused the session's lock; session ended when the session's check failed; and
    /// not decided when another check failed, since another writer changed what the attempt read.
    /// </returns>
    /// <exception cref="ArgumentNullException">The grant or the attempt is null.</exception>
    /// <exception cref="CoordinationException">
    /// The request failed, Consul refused another write, or Consul applied the transaction and named no index at which
    /// it created the key.
    /// </exception>
    public async ValueTask<(bool Done, LeaseAcquireStatus Status, FencingToken? Token)> CreateAsync(
        ConsulGrantWrite write,
        ConsulGrantAttempt attempt,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(attempt);

        var count = attempt.Checks.Length + attempt.Writes.Length + GrantOperations;
        List<ConsulTxnKv> operations = new(count);
        if (write.Terms.IsBoundToSession)
        {
            var session = write.Terms.Session.Value;
            var marker = Keys.ForSession(write.Resource.Keyspace, session);
            var holds = ConsulOperations.CheckSession(marker, session);
            operations.Add(holds);
        }

        foreach (var check in attempt.Checks)
        {
            operations.Add(check);
        }

        // A key past its deadline is replaced by its index, and an absent one is created.
        var guard = attempt.Stored is { } stored
            ? ConsulOperations.DeleteCas(attempt.Path, stored.ModifyIndex)
            : ConsulOperations.CheckNotExists(attempt.Path);
        operations.Add(guard);
        foreach (var other in attempt.Writes)
        {
            operations.Add(other);
        }

        var keyspacePath = AddWrite(operations, write, attempt);
        var (failed, index) = await Store
            .TransactCreatingAsync(operations, attempt.Path, keyspacePath, cancellationToken)
            .ConfigureAwait(false);

        return failed switch
        {
            ConsulStore.Applied => (
                true,
                LeaseAcquireStatus.Acquired,
                ConsulGrants.CreatedAt(index)
            ),
            ConsulStore.LockRefused => (true, LeaseAcquireStatus.Held, null),
            0 when write.Terms.IsBoundToSession => (true, LeaseAcquireStatus.SessionEnded, null),
            _ => (false, LeaseAcquireStatus.Held, null),
        };
    }

    /// <summary>
    /// Renews a grant with a time to live: one consistent read of its key, then one transaction that writes the key
    /// with a new deadline while it is as the read found it. A change by another writer repeats the attempt.
    /// </summary>
    /// <param name="grant">The grant.</param>
    /// <param name="timeToLive">The duration to extend the grant by, from the attempt.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>True when the grant was renewed, and false when its key no longer holds it.</returns>
    /// <exception cref="ArgumentNullException">The grant or the time to live is null.</exception>
    /// <exception cref="CoordinationException">
    /// A request failed, Consul refused the write, the key's value isn't one the provider wrote, or every attempt met
    /// a change by another writer.
    /// </exception>
    public async ValueTask<bool> RenewAsync(
        ConsulHeldGrant grant,
        TimeToLive timeToLive,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(grant);
        ArgumentNullException.ThrowIfNull(timeToLive);

        return await Conflicts
            .RunAsync(token => RenewOnceAsync(grant, timeToLive, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Releases a grant: one consistent read of its key, then one transaction that deletes the key after a check of the
    /// index the read found. A change by another writer repeats the attempt.
    /// </summary>
    /// <param name="grant">The grant.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>True when the grant was released, and false when its key no longer holds it.</returns>
    /// <exception cref="ArgumentNullException">The grant is null.</exception>
    /// <exception cref="CoordinationException">
    /// A request failed, Consul refused the delete, the key's value isn't one the provider wrote, or every attempt met
    /// a change by another writer.
    /// </exception>
    public async ValueTask<bool> ReleaseAsync(
        ConsulHeldGrant grant,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(grant);

        return await Conflicts
            .RunAsync(token => ReleaseOnceAsync(grant, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Adds the write of a grant's key: a lock by the grant's session, or a <c>set</c> with the grant's deadline, its
    /// expiry entry and the keyspace's registration.
    /// </summary>
    /// <param name="operations">The operations of the transaction, which the write follows.</param>
    /// <param name="write">The grant.</param>
    /// <param name="attempt">The attempt.</param>
    /// <returns>
    /// The path of the keyspace, for a grant with a deadline, or null for a grant bound to a session.
    /// </returns>
    private string? AddWrite(
        List<ConsulTxnKv> operations,
        ConsulGrantWrite write,
        ConsulGrantAttempt attempt
    )
    {
        if (write.Terms.IsBoundToSession)
        {
            var unbounded = ConsulOperations.Set(attempt.Path, write.Value, 0);
            var locked = ConsulOperations.Lock(unbounded, write.Terms.Session.Value);
            operations.Add(locked);

            return null;
        }

        var deadline = ConsulDeadline.From(attempt.Now, write.Terms.TimeToLive);
        var set = ConsulOperations.Set(attempt.Path, write.Value, deadline);
        operations.Add(set);
        var expiring = new ConsulExpiringKey(write.KeyspacePath, attempt.Path, deadline);
        Expiry.AddEntries(operations, expiring);

        return write.KeyspacePath;
    }

    /// <summary>
    /// Makes one attempt to renew a grant.
    /// </summary>
    /// <param name="grant">The grant.</param>
    /// <param name="timeToLive">The duration to extend the grant by.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the attempt decided, and whether it renewed the grant.</returns>
    /// <exception cref="CoordinationException">
    /// A request failed, Consul refused the write, or the key's value isn't one the provider wrote.
    /// </exception>
    private async ValueTask<(bool Done, bool Result)> RenewOnceAsync(
        ConsulHeldGrant grant,
        TimeToLive timeToLive,
        CancellationToken cancellationToken
    )
    {
        var now = ConsulDeadline.Now(Time);
        var stored = await ReadHeldAsync(grant, now, cancellationToken).ConfigureAwait(false);
        if (stored is null)
        {
            return (true, false);
        }

        var deadline = ConsulDeadline.From(now, timeToLive);
        var keyspacePath = Keys.ForKeyspace(grant.Resource.Keyspace);
        var value = ConsulStates.WriteGrant(grant.Resource, grant.Owner);
        var unchanged = ConsulOperations.CheckIndex(grant.Path, stored.ModifyIndex);
        var set = ConsulOperations.Set(grant.Path, value, deadline);
        List<ConsulTxnKv> operations = new(RenewOperations) { unchanged, set };
        var expiring = new ConsulExpiringKey(keyspacePath, grant.Path, deadline);
        Expiry.AddEntries(operations, expiring);

        var failed = await Store
            .TransactExpiringAsync(operations, keyspacePath, cancellationToken)
            .ConfigureAwait(false);

        return (failed == ConsulStore.Applied, true);
    }

    /// <summary>
    /// Makes one attempt to release a grant.
    /// </summary>
    /// <param name="grant">The grant.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the attempt decided, and whether it released the grant.</returns>
    /// <exception cref="CoordinationException">
    /// A request failed, Consul refused the delete, or the key's value isn't one the provider wrote.
    /// </exception>
    private async ValueTask<(bool Done, bool Result)> ReleaseOnceAsync(
        ConsulHeldGrant grant,
        CancellationToken cancellationToken
    )
    {
        var now = ConsulDeadline.Now(Time);
        var stored = await ReadHeldAsync(grant, now, cancellationToken).ConfigureAwait(false);
        if (stored is null)
        {
            return (true, false);
        }

        // A delete-cas of a key that is already gone applies, so the key's own check comes before its delete.
        var unchanged = ConsulOperations.CheckIndex(grant.Path, stored.ModifyIndex);
        var delete = ConsulOperations.Delete(grant.Path);
        ConsulTxnKv[] operations = [unchanged, delete];

        var failed = await Store.TransactAsync(operations, cancellationToken).ConfigureAwait(false);

        return (failed == ConsulStore.Applied, true);
    }

    /// <summary>
    /// Reads a grant's key consistently.
    /// </summary>
    /// <param name="grant">The grant.</param>
    /// <param name="now">The instant that the attempt read, as Unix milliseconds.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The key, or null when it is absent, past its deadline or holds another grant.</returns>
    /// <exception cref="CoordinationException">
    /// The request failed, or the key's value isn't one the provider wrote.
    /// </exception>
    private async ValueTask<ConsulKvEntry?> ReadHeldAsync(
        ConsulHeldGrant grant,
        long now,
        CancellationToken cancellationToken
    )
    {
        var stored = await Store
            .ReadLiveAsync(grant.Path, now, cancellationToken)
            .ConfigureAwait(false);
        if (stored is null || !ConsulGrants.Holds(stored, grant.Token, grant.Owner))
        {
            return null;
        }

        return stored;
    }
}
