// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.CompilerServices;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Ownership;
using NCode.Coordination.Etcd.Records;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Values;
using NCode.Coordination.Etcd.Watches;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Elections;

/// <summary>
/// The elections of the etcd provider: a leadership is the role's key, created with the leader's value and the
/// leadership's owner token, and attached to its session's lease or to a lease of its time to live; the key's creation
/// revision is the leader's term.
/// </summary>
/// <param name="grants">The grants' keys.</param>
/// <param name="keys">The key encoding under the provider's prefix.</param>
/// <param name="tokens">The source of the leaderships' owner tokens.</param>
/// <param name="watches">The watches that an election watch reads.</param>
/// <exception cref="ArgumentNullException">The grants, the keys, the tokens or the watches is null.</exception>
// ADR-1013 rules 3 and 6, ADR-1050 rules 4 and 7, and ADR-1051 rule 7.
internal sealed class EtcdElectionService(
    EtcdGrants grants,
    EtcdKeys keys,
    IEtcdTokens tokens,
    EtcdWatches watches
) : IElectionService
{
    /// <summary>
    /// Reads the leader that a role's key holds.
    /// </summary>
    /// <param name="role">The role.</param>
    /// <param name="holder">The role's key.</param>
    /// <param name="state">The state that the key's value holds.</param>
    /// <returns>The leader, whose term is the key's creation revision.</returns>
    /// <exception cref="CoordinationException">The state holds no leader's value, which is unavailable.</exception>
    private static Leader ToLeader(CoordinationKey role, EtcdKeyValue holder, EtcdState state)
    {
        var data = EtcdStates.ReadLeaderValue(state);
        var term = new FencingToken(holder.CreateRevision);

        return new Leader(role, term, data);
    }

    /// <summary>
    /// Reads the view of a role from its key.
    /// </summary>
    /// <param name="role">The role.</param>
    /// <param name="holder">The role's key, or null when it is absent.</param>
    /// <returns>The view, with no leader when the key is absent.</returns>
    /// <exception cref="CoordinationException">The key holds a value the provider didn't write.</exception>
    private static ElectionView ToView(CoordinationKey role, EtcdKeyValue? holder)
    {
        if (holder is null)
        {
            return new ElectionView(role, null);
        }

        var state = EtcdStates.Read(holder.Value);
        var leader = ToLeader(role, holder, state);
        return new ElectionView(role, leader);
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
    /// Gets the source of the leaderships' owner tokens.
    /// </summary>
    private IEtcdTokens Tokens { get; } = tokens ?? throw new ArgumentNullException(nameof(tokens));

    /// <summary>
    /// Gets the watches that an election watch reads.
    /// </summary>
    private EtcdWatches Watches { get; } =
        watches ?? throw new ArgumentNullException(nameof(watches));

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one transaction that creates the role's key only while it is absent, and, for a leadership
    /// bound to a session, only while the session's marker key is present; its failure branch reads the key of the
    /// role's leader.
    /// </remarks>
    public async ValueTask<ElectionResult> TryLeadAsync(
        CoordinationKey role,
        ReadOnlyMemory<byte> value,
        LeaseTerms terms,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(role);
        EtcdCall.CheckValue(value, nameof(value));
        ArgumentNullException.ThrowIfNull(terms);
        EtcdCall.Check(options, cancellationToken);

        var name = Keys.ForKey(role, EtcdKeys.Elections);
        var owner = Tokens.NextOwnerToken();
        var segments = EtcdStates.SegmentsOf(role);
        var data = value.ToArray();
        var state = new EtcdState
        {
            Version = EtcdStates.CurrentVersion,
            Key = segments,
            Owner = owner,
            Data = data,
        };
        var stored = EtcdStates.Serialize(state);
        var grant = new EtcdNewGrant(role, name, stored, terms);

        var attempt = await Grants.CreateAsync(grant, cancellationToken).ConfigureAwait(false);
        switch (attempt.Outcome)
        {
            case EtcdGrantOutcome.Created:
                var term = new FencingToken(attempt.Revision);
                var leader = new Leader(role, term, data);
                var ownerToken = new OwnerToken(owner);
                var leadership = new Leadership(leader, ownerToken, terms);
                return ElectionResult.Elected(leadership);
            case EtcdGrantOutcome.HeldBySession when attempt.Holder is { } holder:
                var heldState = EtcdStates.Read(holder.Value);
                var heldOwner = EtcdStates.ReadOwner(heldState);
                var heldLeader = ToLeader(role, holder, heldState);
                var existing = new Leadership(heldLeader, heldOwner, terms);
                return ElectionResult.Elected(existing);
            case EtcdGrantOutcome.SessionEnded:
                return ElectionResult.SessionEnded;
            default:
                return ElectionResult.Led;
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the role's key, then, while the leadership still holds it, puts it again on a lease of the
    /// time to live in a transaction that holds only while no other writer changed it, and tries again when one did.
    /// </remarks>
    public async ValueTask<bool> RenewAsync(
        Leadership leadership,
        TimeToLive timeToLive,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(leadership);
        ArgumentNullException.ThrowIfNull(timeToLive);
        EtcdCall.Check(options, cancellationToken);

        EtcdRenewals.ThrowIfBoundToSession(leadership.Terms, nameof(leadership));

        var held = Held(leadership);
        return await Grants.RenewAsync(held, timeToLive, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the role's key, then, while the leadership still holds it, deletes it in a transaction that
    /// holds only while no other writer changed it, and tries again when one did.
    /// </remarks>
    public async ValueTask<bool> ResignAsync(
        Leadership leadership,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(leadership);
        EtcdCall.Check(options, cancellationToken);

        var held = Held(leadership);
        return await Grants.ReleaseAsync(held, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one read of the role's key.
    /// </remarks>
    public async ValueTask<ElectionView> ReadAsync(
        CoordinationKey role,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(role);
        EtcdCall.Check(options, cancellationToken);

        return await ReadViewAsync(role, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The watch reads the role's key, then watches it from the read's revision and yields a view at each change of
    /// term or of presence. When etcd compacted the revision the watch would resume from, it reads the key again and
    /// yields the view when its term differs.
    /// </remarks>
    public IAsyncEnumerable<ElectionView> WatchAsync(
        CoordinationKey role,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(role);
        EtcdCall.Check(options, cancellationToken);

        return WatchCoreAsync(role, cancellationToken);
    }

    /// <summary>
    /// Reads the view of a role from its key.
    /// </summary>
    /// <param name="role">The role.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The view, with no leader when the key is absent.</returns>
    /// <exception cref="CoordinationException">
    /// The request failed, or the key holds a value the provider didn't write.
    /// </exception>
    private async ValueTask<ElectionView> ReadViewAsync(
        CoordinationKey role,
        CancellationToken cancellationToken
    )
    {
        var name = Keys.ForKey(role, EtcdKeys.Elections);
        var holder = await Grants.ReadAsync(name, cancellationToken).ConfigureAwait(false);

        return ToView(role, holder);
    }

    /// <summary>
    /// Streams the views of a watch: the role at the start, then each view whose leader's term differs from the last
    /// view's. A put of the role's key whose creation revision is the last view's term renews the same leader, so the
    /// watch decodes no value of it.
    /// </summary>
    /// <param name="role">The role to watch.</param>
    /// <param name="cancellationToken">The token that cancels the stream.</param>
    /// <returns>A stream of views.</returns>
    private async IAsyncEnumerable<ElectionView> WatchCoreAsync(
        CoordinationKey role,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var name = Keys.ForKey(role, EtcdKeys.Elections);
        var range = new EtcdWatchRange(name, null);
        ElectionView? last = null;

        while (true)
        {
            var read = await Watches
                .ReadAsync(range, false, cancellationToken)
                .ConfigureAwait(false);
            var revision = EtcdRecordRequests.RevisionOf(read.Header, false);
            var holder = read.Kvs is [var current] ? current : null;
            if (last is null || holder?.CreateRevision != last.Leader?.Term.Value)
            {
                last = ToView(role, holder);
                yield return last;
            }

            var batches = Watches.WatchAsync(range, revision.Value + 1, cancellationToken);
            await foreach (var batch in batches.ConfigureAwait(false))
            {
                if (batch.IsCompacted)
                {
                    break;
                }

                foreach (var change in batch.Events)
                {
                    var next = change.IsDelete ? null : change.Kv;
                    if (next?.CreateRevision == last.Leader?.Term.Value)
                    {
                        continue;
                    }

                    last = ToView(role, next);
                    yield return last;
                }
            }
        }
    }

    /// <summary>
    /// Names the key of a leadership and the tokens that its holder keeps.
    /// </summary>
    /// <param name="leadership">The leadership.</param>
    /// <returns>The held grant.</returns>
    private EtcdHeldGrant Held(Leadership leadership)
    {
        var name = Keys.ForKey(leadership.Leader.Role, EtcdKeys.Elections);

        return new EtcdHeldGrant(name, leadership.Owner, leadership.Leader.Term);
    }
}
