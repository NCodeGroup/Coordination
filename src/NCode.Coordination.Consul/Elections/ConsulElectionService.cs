// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.CompilerServices;
using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Ownership;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Watches;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Elections;

/// <summary>
/// The elections of the Consul provider: a leadership is the role's one key, which holds the leadership's owner token
/// and the leader's value and which the leadership's session locks or whose flags hold its deadline; the index at
/// which Consul created the key is the leader's term.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <param name="tokens">The source of the owner tokens.</param>
/// <param name="watches">What the watches of the provider share.</param>
/// <exception cref="ArgumentNullException">
/// The store, the source of the tokens or what the watches share is null.
/// </exception>
// ADR-1013 rules 3 to 6, ADR-1040 rules 2 to 4, ADR-1042 rules 3 to 5 and ADR-1043 rules 2, 6 and 8.
internal sealed class ConsulElectionService(
    ConsulStore store,
    IConsulTokens tokens,
    ConsulWatches watches
) : IElectionService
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
    /// Gets what the watches of the provider share.
    /// </summary>
    private ConsulWatches Watches { get; } =
        watches ?? throw new ArgumentNullException(nameof(watches));

    /// <summary>
    /// Gets what acquires, renews and releases the keys of the grants.
    /// </summary>
    private ConsulGrantor Grantor { get; } = new(store);

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    private ConsulKeys Keys => Store.Keys;

    /// <summary>
    /// Gets the clock that the deadlines are measured on.
    /// </summary>
    private TimeProvider Time => Store.Time;

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the role's key consistently. A live key is led, unless the terms' session locks it, which
    /// gets its leadership back. Otherwise one transaction creates the key, or replaces one past its deadline by its
    /// index, with a new owner token and the value, locked by the terms' session after a check that the session holds
    /// its marker key, or with the deadline of the terms' time to live, its expiry entry and the keyspace's
    /// registration. A session that has ended, or that the provider never issued in the role's keyspace, is session
    /// ended, and a lock that Consul refuses, such as within a lock delay, is led.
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
        ConsulCall.CheckValue(value, nameof(value));
        ArgumentNullException.ThrowIfNull(terms);
        ConsulCall.Check(options, cancellationToken);

        var owner = Tokens.NextOwnerToken();
        var grant = Grantor.Prepare(role, terms, owner);
        if (grant is null)
        {
            return ElectionResult.SessionEnded;
        }

        var data = value.ToArray();
        var write = grant with { Data = data };
        var path = Keys.ForKey(role, ConsulKeys.Elections);
        var outcome = await Grantor
            .AcquireAsync(write, path, cancellationToken)
            .ConfigureAwait(false);
        if (outcome is not { Token: { } term, Owner: { } holder })
        {
            return outcome.Status == LeaseAcquireStatus.SessionEnded
                ? ElectionResult.SessionEnded
                : ElectionResult.Led;
        }

        // A session that already leads gets back the value that its key holds.
        var published = outcome.Holder is { } held ? ConsulStates.ReadData(held.Value) : data;
        var leader = ToLeader(role, term, published);
        var leadership = new Leadership(leader, holder, terms);

        return ElectionResult.Elected(leadership);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the role's key consistently, and when it holds the leadership, one transaction writes the
    /// new deadline while the key is as the read found it, keeping the leader's value, with its expiry entry and the
    /// keyspace's registration.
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
        ConsulGrantor.CheckRenewable(leadership.Terms, nameof(leadership));
        ConsulCall.Check(options, cancellationToken);

        var held = HeldOf(leadership);

        return await Grantor.RenewAsync(held, timeToLive, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the role's key consistently, and when it holds the leadership, one transaction deletes the
    /// key after a check of the index the read found.
    /// </remarks>
    public async ValueTask<bool> ResignAsync(
        Leadership leadership,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(leadership);
        ConsulCall.Check(options, cancellationToken);

        var held = HeldOf(leadership);

        return await Grantor.ReleaseAsync(held, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one consistent read of the role's key, which has no leader when the key is absent or past its
    /// deadline on the provider's clock.
    /// </remarks>
    public async ValueTask<ElectionView> ReadAsync(
        CoordinationKey role,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(role);
        ConsulCall.Check(options, cancellationToken);

        var path = Keys.ForKey(role, ConsulKeys.Elections);
        var now = ConsulDeadline.Now(Time);
        var stored = await Store.ReadLiveAsync(path, now, cancellationToken).ConfigureAwait(false);

        return ToView(role, stored);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The watch reads the role's key consistently and yields that view, then reads the key in blocking reads from each
    /// answer's index, and once the leader's deadline passes on the provider's clock, and yields each view whose term
    /// or presence differs from the last view's; a leader past its deadline is none.
    /// </remarks>
    public IAsyncEnumerable<ElectionView> WatchAsync(
        CoordinationKey role,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(role);
        ConsulCall.Check(options, cancellationToken);

        return WatchCoreAsync(role, cancellationToken);
    }

    /// <summary>
    /// Creates the leader of a role.
    /// </summary>
    /// <param name="role">The role.</param>
    /// <param name="term">The leader's term.</param>
    /// <param name="data">The value that the leader publishes.</param>
    /// <returns>The leader.</returns>
    /// <exception cref="CoordinationException">
    /// The value is longer than the largest value, so the key's value isn't one the provider wrote, with code
    /// <c>unavailable</c> and the outcome known.
    /// </exception>
    private static Leader ToLeader(CoordinationKey role, FencingToken term, byte[] data)
    {
        try
        {
            return new Leader(role, term, data);
        }
        catch (ArgumentException exception)
        {
            throw ConsulStates.Unreadable(exception);
        }
    }

    /// <summary>
    /// Reads the view of a role from its key.
    /// </summary>
    /// <param name="role">The role.</param>
    /// <param name="stored">The role's key as a read found it, or null when it is absent or past its deadline.</param>
    /// <returns>The view, with no leader when the key is absent or past its deadline.</returns>
    /// <exception cref="CoordinationException">
    /// The key's value isn't one the provider wrote, or Consul gave no index at which it created the key, with code
    /// <c>unavailable</c> and the outcome known.
    /// </exception>
    private static ElectionView ToView(CoordinationKey role, ConsulKvEntry? stored)
    {
        if (stored is null)
        {
            return new ElectionView(role, null);
        }

        var (term, _) = ConsulGrants.ReadGrant(stored);
        var data = ConsulStates.ReadData(stored.Value);
        var leader = ToLeader(role, term, data);

        return new ElectionView(role, leader);
    }

    /// <summary>
    /// Returns the live key that a read of a role's key found, at an instant on the provider's clock.
    /// </summary>
    /// <param name="found">The read.</param>
    /// <param name="now">The instant, as Unix milliseconds.</param>
    /// <returns>The key, or null when it is absent or past its deadline.</returns>
    private static ConsulKvEntry? LiveOf(ConsulKvRead found, long now)
    {
        if (found.Entries.IsEmpty)
        {
            return null;
        }

        var stored = found.Entries[0];

        return ConsulDeadline.IsPast(stored.Flags, now) ? null : stored;
    }

    /// <summary>
    /// Streams the views of a watch: the role at the start, then each view whose term or presence differs from the last
    /// view's.
    /// </summary>
    /// <param name="role">The role to watch.</param>
    /// <param name="cancellationToken">The token that cancels the stream.</param>
    /// <returns>A stream of views.</returns>
    private async IAsyncEnumerable<ElectionView> WatchCoreAsync(
        CoordinationKey role,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var path = Keys.ForKey(role, ConsulKeys.Elections);
        var cursor = Watches.OpenKey(path);
        var latest = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
        var started = ConsulDeadline.Now(Time);
        var holder = LiveOf(latest, started);
        var last = ToView(role, holder);

        yield return last;

        while (true)
        {
            // A leader with a time to live leaves the role at its deadline, which no write marks.
            var deadline = holder?.Flags ?? 0;
            var answer = await cursor
                .NextBeforeAsync(deadline, cancellationToken)
                .ConfigureAwait(false);
            latest = answer?.Read ?? latest;
            var now = ConsulDeadline.Now(Time);
            holder = LiveOf(latest, now);
            var view = ToView(role, holder);
            if (view.Leader?.Term != last.Leader?.Term)
            {
                last = view;
                yield return view;
            }
        }
    }

    /// <summary>
    /// Returns the leadership that a caller holds, with the path of its key.
    /// </summary>
    /// <param name="leadership">The leadership.</param>
    /// <returns>The grant, with the path of its key.</returns>
    private ConsulHeldGrant HeldOf(Leadership leadership)
    {
        var role = leadership.Leader.Role;
        var path = Keys.ForKey(role, ConsulKeys.Elections);

        return new ConsulHeldGrant
        {
            Resource = role,
            Path = path,
            Token = leadership.Leader.Term,
            Owner = leadership.Owner,
        };
    }
}
