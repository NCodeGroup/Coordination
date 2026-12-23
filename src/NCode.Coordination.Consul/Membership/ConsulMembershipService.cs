// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Records;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Sessions;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Watches;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Membership;

/// <summary>
/// The membership of the Consul provider: each member is a key under the group, for its node id, that holds its
/// address and metadata and that its session locks, so Consul deletes it when the session ends.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <param name="watches">What the watches of the provider share.</param>
/// <exception cref="ArgumentNullException">The store or what the watches share is null.</exception>
// ADR-1013 rule 2, ADR-1040 rules 2 to 4, ADR-1042 rule 3 and ADR-1043 rules 2, 5 and 8.
internal sealed class ConsulMembershipService(ConsulStore store, ConsulWatches watches)
    : IMembershipService
{
    /// <summary>
    /// The most operations of a join's or a leave's transaction for each member's key that its read found: the key's
    /// check and its delete.
    /// </summary>
    private const int EntryOperations = 2;

    /// <summary>
    /// The operations of a join's transaction besides those of the keys that its read found: the check of the
    /// session's marker, the check of the member's key and its lock.
    /// </summary>
    private const int JoinOperations = 3;

    /// <summary>
    /// The position in a join's transaction of the check that the session holds its marker key, which comes first.
    /// </summary>
    private const int SessionCheck = 0;

    /// <summary>
    /// Gets what the services of the primitives share.
    /// </summary>
    private ConsulStore Store { get; } = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>
    /// Gets what the watches of the provider share.
    /// </summary>
    private ConsulWatches Watches { get; } =
        watches ?? throw new ArgumentNullException(nameof(watches));

    /// <summary>
    /// Gets the seam that sends the requests to Consul.
    /// </summary>
    private ConsulServer Server => Store.Server;

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    private ConsulKeys Keys => Store.Keys;

    /// <summary>
    /// Gets the loop that repeats an attempt that another writer's change stopped.
    /// </summary>
    private ConsulConflicts Conflicts => Store.Conflicts;

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the group's members consistently, then, in one transaction that first checks that the
    /// session holds its marker key and that none of the keys it relies on changed, locks the member's key with the
    /// session and deletes the session's entries under other node ids; it tries again when a key changed. A node id
    /// whose key another session holds, or that a lock delay keeps free, is taken.
    /// </remarks>
    public async ValueTask<MembershipJoinStatus> JoinAsync(
        CoordinationKey group,
        Member member,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(member);
        ConsulCall.Check(options, cancellationToken);

        if (!ConsulSessionIds.TryParse(member.Session, group.Keyspace, out var session))
        {
            return MembershipJoinStatus.SessionEnded;
        }

        return await Conflicts
            .RunAsync(token => JoinOnceAsync(group, member, session, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the group's members consistently, then deletes the session's entries in one transaction
    /// that first checks that none of them changed, and tries again when one did.
    /// </remarks>
    public async ValueTask LeaveAsync(
        CoordinationKey group,
        SessionId session,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(session);
        ConsulCall.Check(options, cancellationToken);

        if (!ConsulSessionIds.TryParse(session, group.Keyspace, out var id))
        {
            return;
        }

        await Conflicts
            .RunAsync(token => LeaveOnceAsync(group, id, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one consistent read of the group's members, whose revision is the read's index, raised to the
    /// highest modify index of the members.
    /// </remarks>
    public async ValueTask<MembershipView> ReadAsync(
        CoordinationKey group,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(group);
        ConsulCall.Check(options, cancellationToken);

        var found = await ReadMembersAsync(group, cancellationToken).ConfigureAwait(false);

        return ToView(group, found);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The watch reads the group's members consistently and yields that view, then takes the answers of the blocking
    /// reads that the provider's watches of them share and yields the view of each answer whose members differ from
    /// the last view's.
    /// </remarks>
    public IAsyncEnumerable<MembershipView> WatchAsync(
        CoordinationKey group,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(group);
        ConsulCall.Check(options, cancellationToken);

        return WatchCoreAsync(group, cancellationToken);
    }

    /// <summary>
    /// Returns the path of a member's key and the ID in Consul of the session that holds it.
    /// </summary>
    /// <param name="entry">The member's key as a read found it.</param>
    /// <returns>The key's path and the session's ID.</returns>
    /// <exception cref="CoordinationException">
    /// The key names no path or no session, which no key the provider wrote for a member lacks, with code
    /// <c>unavailable</c> and the outcome known.
    /// </exception>
    private static (string Path, string Session) HolderOf(ConsulKvEntry entry)
    {
        if (entry is not { Key: { } path, Session: { } session })
        {
            throw ConsulStates.Unreadable(null);
        }

        return (path, session);
    }

    /// <summary>
    /// Reads the view of a group from a read of its members.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <param name="found">The read of the group's members, in Consul's order of their paths.</param>
    /// <returns>The view, at the read's revision.</returns>
    /// <exception cref="CoordinationException">
    /// A member's key isn't one the provider wrote, with code <c>unavailable</c> and the outcome known.
    /// </exception>
    private static MembershipView ToView(CoordinationKey group, ConsulKvRead found)
    {
        List<Member> members = new(found.Entries.Length);
        foreach (var entry in found.Entries)
        {
            var (_, holder) = HolderOf(entry);
            var session = new SessionId(group.Keyspace, holder);
            var member = ConsulStates.ReadGroupMember(entry.Value, session);
            members.Add(member);
        }

        var revision = ConsulRecords.RevisionOf(found);

        return new MembershipView(group, revision, members);
    }

    /// <summary>
    /// Determines whether two views hold the same members, in the same order.
    /// </summary>
    /// <param name="first">The first view.</param>
    /// <param name="second">The second view.</param>
    /// <returns>True when each member of one has the session, node id, address and metadata of the other's.</returns>
    private static bool HaveSameMembers(MembershipView first, MembershipView second)
    {
        if (first.Members.Length != second.Members.Length)
        {
            return false;
        }

        for (var position = 0; position < first.Members.Length; position++)
        {
            var one = first.Members[position];
            var other = second.Members[position];
            if (
                !one.Session.Equals(other.Session)
                || !string.Equals(one.NodeId, other.NodeId, StringComparison.Ordinal)
                || !string.Equals(one.Address, other.Address, StringComparison.Ordinal)
                || !HaveSameMetadata(one.Metadata, other.Metadata)
            )
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Determines whether two members' metadata hold the same names and values.
    /// </summary>
    /// <param name="first">The first metadata.</param>
    /// <param name="second">The second metadata.</param>
    /// <returns>True when each name of one has the same value in the other.</returns>
    private static bool HaveSameMetadata(
        ImmutableDictionary<string, string> first,
        ImmutableDictionary<string, string> second
    )
    {
        if (first.Count != second.Count)
        {
            return false;
        }

        foreach (var (name, value) in first)
        {
            if (
                !second.TryGetValue(name, out var other)
                || !string.Equals(value, other, StringComparison.Ordinal)
            )
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Makes one attempt to join a group.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <param name="member">The member.</param>
    /// <param name="session">The ID in Consul of the member's session.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the attempt decided, and the status.</returns>
    /// <exception cref="CoordinationException">
    /// A request failed, Consul refused a write, or a member's key isn't one the provider wrote.
    /// </exception>
    private async ValueTask<(bool Done, MembershipJoinStatus Status)> JoinOnceAsync(
        CoordinationKey group,
        Member member,
        string session,
        CancellationToken cancellationToken
    )
    {
        var segment = KeySegment.FromString(member.NodeId);
        var path = Keys.ForMember(group, ConsulKeys.Groups, segment);
        var found = await ReadMembersAsync(group, cancellationToken).ConfigureAwait(false);

        // The session's check comes first, so its failure is the first check's; then each key the join relies on is
        // checked as the read found it, before any write.
        var marker = Keys.ForSession(group.Keyspace, session);
        var holds = ConsulOperations.CheckSession(marker, session);
        var capacity = (found.Entries.Length * EntryOperations) + JoinOperations;
        List<ConsulTxnKv> checks = new(capacity) { holds };
        List<ConsulTxnKv> writes = new(found.Entries.Length + 1);
        ConsulKvEntry? current = null;
        foreach (var entry in found.Entries)
        {
            var (entryPath, holder) = HolderOf(entry);
            if (string.Equals(entryPath, path, StringComparison.Ordinal))
            {
                current = entry;
            }
            else if (string.Equals(holder, session, StringComparison.Ordinal))
            {
                // A delete of a key that is already gone applies, so the key's check comes before its delete.
                var unchanged = ConsulOperations.CheckIndex(entryPath, entry.ModifyIndex);
                var delete = ConsulOperations.Delete(entryPath);
                checks.Add(unchanged);
                writes.Add(delete);
            }
        }

        if (
            current is not null
            && !string.Equals(current.Session, session, StringComparison.Ordinal)
        )
        {
            return (true, MembershipJoinStatus.NodeIdTaken);
        }

        var guard = ConsulOperations.Unchanged(path, current);
        var value = ConsulStates.WriteGroupMember(group, member);
        var set = ConsulOperations.Set(path, value, 0);
        var locked = ConsulOperations.Lock(set, session);
        checks.Add(guard);
        writes.Add(locked);
        checks.AddRange(writes);

        var failed = await Store.TransactAsync(checks, cancellationToken).ConfigureAwait(false);

        return failed switch
        {
            ConsulStore.Applied => (true, MembershipJoinStatus.Joined),
            ConsulStore.LockRefused => (true, MembershipJoinStatus.NodeIdTaken),
            SessionCheck => (true, MembershipJoinStatus.SessionEnded),
            _ => (false, MembershipJoinStatus.Joined),
        };
    }

    /// <summary>
    /// Makes one attempt to leave a group.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <param name="session">The ID in Consul of the leaving session.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the attempt decided: it deleted the session's entries, or the group holds none.</returns>
    /// <exception cref="CoordinationException">
    /// A request failed, Consul refused a delete, or a member's key isn't one the provider wrote.
    /// </exception>
    private async ValueTask<(bool Done, bool Result)> LeaveOnceAsync(
        CoordinationKey group,
        string session,
        CancellationToken cancellationToken
    )
    {
        var found = await ReadMembersAsync(group, cancellationToken).ConfigureAwait(false);

        List<ConsulTxnKv> checks = new(found.Entries.Length * EntryOperations);
        List<ConsulTxnKv> deletes = new(found.Entries.Length);
        foreach (var entry in found.Entries)
        {
            var (path, holder) = HolderOf(entry);
            if (string.Equals(holder, session, StringComparison.Ordinal))
            {
                // A delete of a key that is already gone applies, so the key's check comes before its delete.
                var unchanged = ConsulOperations.CheckIndex(path, entry.ModifyIndex);
                var delete = ConsulOperations.Delete(path);
                checks.Add(unchanged);
                deletes.Add(delete);
            }
        }

        if (deletes.Count == 0)
        {
            return (true, true);
        }

        checks.AddRange(deletes);
        var failed = await Store.TransactAsync(checks, cancellationToken).ConfigureAwait(false);

        return (failed == ConsulStore.Applied, true);
    }

    /// <summary>
    /// Reads the keys of a group's members consistently.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The read, with the members' keys in Consul's order of their paths.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    private async ValueTask<ConsulKvRead> ReadMembersAsync(
        CoordinationKey group,
        CancellationToken cancellationToken
    )
    {
        var prefix = Keys.ForMembers(group, ConsulKeys.Groups);
        var read = new ConsulRead { Recurse = true, Consistent = true };

        return await Server.ReadAsync(prefix, read, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Streams the views of a watch: the group at the start, then each view whose members differ from the last view's.
    /// </summary>
    /// <param name="group">The group to watch.</param>
    /// <param name="cancellationToken">The token that cancels the stream.</param>
    /// <returns>A stream of views.</returns>
    private async IAsyncEnumerable<MembershipView> WatchCoreAsync(
        CoordinationKey group,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var prefix = Keys.ForMembers(group, ConsulKeys.Groups);
        using var cursor = Watches.OpenPrefix(prefix);
        var found = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
        var last = ToView(group, found);

        yield return last;

        while (true)
        {
            var answer = await cursor.NextAsync(cancellationToken).ConfigureAwait(false);
            var view = ToView(group, answer.Read);
            if (!HaveSameMembers(view, last))
            {
                last = view;
                yield return view;
            }
        }
    }
}
