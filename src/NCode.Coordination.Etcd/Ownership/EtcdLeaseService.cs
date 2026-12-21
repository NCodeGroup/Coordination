// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Values;

namespace NCode.Coordination.Etcd.Ownership;

/// <summary>
/// The leases of the etcd provider: a grant is the resource's key, created with the grant's owner token and attached
/// to its session's lease or to a lease of its time to live; the key's creation revision is the grant's fencing token.
/// </summary>
/// <param name="grants">The grants' keys.</param>
/// <param name="keys">The key encoding under the provider's prefix.</param>
/// <param name="tokens">The source of the grants' owner tokens.</param>
/// <param name="polling">The reads that a wait repeats until the resource is free.</param>
/// <exception cref="ArgumentNullException">The grants, the keys, the tokens or the polling is null.</exception>
// ADR-1013 rules 3 and 4, and ADR-1050 rules 4 and 5.
internal sealed class EtcdLeaseService(
    EtcdGrants grants,
    EtcdKeys keys,
    IEtcdTokens tokens,
    EtcdPolling polling
) : ILeaseService
{
    /// <summary>
    /// The message of the failure of a renewal of a grant bound to a session, which lives as its session does.
    /// </summary>
    public const string BoundToSessionMessage =
        "A grant bound to a session lives as its session does, so it has no time to live to renew.";

    /// <summary>
    /// Refuses to renew a grant bound to a session, which lives as its session does.
    /// </summary>
    /// <param name="terms">The terms of the grant to renew.</param>
    /// <param name="parameterName">The name of the parameter that holds the grant.</param>
    /// <exception cref="ArgumentException">The terms bind the grant to a session.</exception>
    public static void ThrowIfBoundToSession(LeaseTerms terms, string parameterName)
    {
        if (terms.IsBoundToSession)
        {
            throw new ArgumentException(BoundToSessionMessage, parameterName);
        }
    }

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
    /// Gets the reads that a wait repeats until the resource is free.
    /// </summary>
    private EtcdPolling Polling { get; } =
        polling ?? throw new ArgumentNullException(nameof(polling));

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one transaction that creates the resource's key only while it is absent, and, for a grant
    /// bound to a session, only while the session's marker key is present; its failure branch reads the key that holds
    /// the resource.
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
        EtcdCall.Check(options, cancellationToken);

        var name = Keys.ForKey(resource, EtcdKeys.Leases);
        var owner = Tokens.NextOwnerToken();
        var segments = EtcdStates.SegmentsOf(resource);
        var state = new EtcdState
        {
            Version = EtcdStates.CurrentVersion,
            Key = segments,
            Owner = owner,
        };
        var value = EtcdStates.Serialize(state);
        var grant = new EtcdNewGrant(resource, name, value, terms);

        var attempt = await Grants.CreateAsync(grant, cancellationToken).ConfigureAwait(false);
        switch (attempt.Outcome)
        {
            case EtcdGrantOutcome.Created:
                var fencingToken = new FencingToken(attempt.Revision);
                var ownerToken = new OwnerToken(owner);
                var created = new LeaseGrant(resource, fencingToken, ownerToken, terms);
                return LeaseAcquireResult.Acquired(created);
            case EtcdGrantOutcome.HeldBySession when attempt.Holder is { Value: var held } holder:
                var heldState = EtcdStates.Read(held);
                var heldOwner = EtcdStates.ReadOwner(heldState);
                var heldToken = new FencingToken(holder.CreateRevision);
                var existing = new LeaseGrant(resource, heldToken, heldOwner, terms);
                return LeaseAcquireResult.Acquired(existing);
            case EtcdGrantOutcome.SessionEnded:
                return LeaseAcquireResult.SessionEnded;
            default:
                return LeaseAcquireResult.Held;
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the resource's key, then, while the grant still holds it, puts it again on a lease of the
    /// time to live in a transaction that holds only while no other writer changed it, and tries again when one did.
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
        EtcdCall.Check(options, cancellationToken);

        ThrowIfBoundToSession(grant.Terms, nameof(grant));

        var held = Held(grant);
        return await Grants.RenewAsync(held, timeToLive, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the resource's key, then, while the grant still holds it, deletes it in a transaction that
    /// holds only while no other writer changed it, and tries again when one did.
    /// </remarks>
    public async ValueTask<bool> ReleaseAsync(
        LeaseGrant grant,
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
    /// The wait reads the resource's key at once and then every <see cref="EtcdPolling.Interval"/> until it is absent.
    /// </remarks>
    public async ValueTask WaitForReleaseAsync(
        CoordinationKey resource,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(resource);
        EtcdCall.Check(options, cancellationToken);

        var name = Keys.ForKey(resource, EtcdKeys.Leases);
        await Polling
            .UntilAsync(token => Grants.IsAbsentAsync(name, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Names the key of a grant and the tokens that its holder keeps.
    /// </summary>
    /// <param name="grant">The grant.</param>
    /// <returns>The held grant.</returns>
    private EtcdHeldGrant Held(LeaseGrant grant)
    {
        var name = Keys.ForKey(grant.Resource, EtcdKeys.Leases);

        return new EtcdHeldGrant(name, grant.Owner, grant.FencingToken);
    }
}
