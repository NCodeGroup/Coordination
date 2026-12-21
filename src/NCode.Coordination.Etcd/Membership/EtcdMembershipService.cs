// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Records;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Sessions;
using NCode.Coordination.Etcd.Values;
using NCode.Coordination.Etcd.Watches;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Membership;

/// <summary>
/// The membership of the etcd provider: each member is a key under the group's name, for its node id, that holds its
/// address and metadata and is attached to its session's lease, so etcd deletes it when the session ends.
/// </summary>
/// <param name="server">The seam to etcd.</param>
/// <param name="keys">The key encoding under the provider's prefix.</param>
/// <param name="conflicts">The loop that repeats an attempt that another writer's change stopped.</param>
/// <param name="watches">The watches that a membership watch reads.</param>
/// <exception cref="ArgumentNullException">The server, the keys, the conflicts or the watches is null.</exception>
// ADR-1013 rule 2, ADR-1048 rule 4, ADR-1050 rules 3 and 8, and ADR-1051 rule 6.
internal sealed class EtcdMembershipService(
    EtcdServer server,
    EtcdKeys keys,
    EtcdConflicts conflicts,
    EtcdWatches watches
) : IMembershipService
{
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

        for (var index = 0; index < first.Members.Length; index++)
        {
            var one = first.Members[index];
            var other = second.Members[index];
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
    /// Writes the value of a member's key.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <param name="member">The member.</param>
    /// <returns>The value: the group's segments, and the member's node id, address and metadata.</returns>
    private static byte[] WriteMember(CoordinationKey group, Member member)
    {
        var segments = EtcdStates.SegmentsOf(group);
        Dictionary<string, string>? metadata = null;
        if (member.Metadata.Count > 0)
        {
            metadata = new Dictionary<string, string>(member.Metadata, StringComparer.Ordinal);
        }

        var state = new EtcdState
        {
            Version = EtcdStates.CurrentVersion,
            Key = segments,
            Node = member.NodeId,
            Address = member.Address,
            Metadata = metadata,
        };

        return EtcdStates.Serialize(state);
    }

    /// <summary>
    /// Reads the view of a group from its members' keys: its members, each with the session whose lease holds its key,
    /// at a revision.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <param name="revision">The revision of the view.</param>
    /// <param name="entries">The members' keys, in etcd's key order.</param>
    /// <returns>The view.</returns>
    /// <exception cref="CoordinationException">A member's key holds a value the provider didn't write.</exception>
    private static MembershipView ToView(
        CoordinationKey group,
        Revision revision,
        IReadOnlyCollection<EtcdKeyValue> entries
    )
    {
        var members = new List<Member>(entries.Count);
        foreach (var entry in entries)
        {
            var state = EtcdStates.Read(entry.Value);
            var session = EtcdSessionIds.Create(group.Keyspace, entry.Lease);
            var member = EtcdStates.ReadGroupMember(state, session);
            members.Add(member);
        }

        return new MembershipView(group, revision, members);
    }

    /// <summary>
    /// Gets the seam to etcd.
    /// </summary>
    private EtcdServer Server { get; } = server ?? throw new ArgumentNullException(nameof(server));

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
    /// Gets the watches that a membership watch reads.
    /// </summary>
    private EtcdWatches Watches { get; } =
        watches ?? throw new ArgumentNullException(nameof(watches));

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the group's members, then, in one transaction that holds only while the session's marker
    /// key is present and none of the keys it relies on changed, puts the member's key with the session's lease and
    /// deletes the session's entries under other node ids; it tries again when a key changed.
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
        EtcdCall.Check(options, cancellationToken);

        if (!EtcdSessionIds.TryParse(member.Session, group.Keyspace, out var lease))
        {
            return MembershipJoinStatus.SessionEnded;
        }

        return await Conflicts
            .RunAsync(token => JoinOnceAsync(group, member, lease, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the group's members, then deletes the session's entries in one transaction that holds only
    /// while none of them changed, and tries again when one did.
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
        EtcdCall.Check(options, cancellationToken);

        if (!EtcdSessionIds.TryParse(session, group.Keyspace, out var lease))
        {
            return;
        }

        await Conflicts
            .RunAsync(token => LeaveOnceAsync(group, lease, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one range of the group's members, at the revision etcd read it at.
    /// </remarks>
    public async ValueTask<MembershipView> ReadAsync(
        CoordinationKey group,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(group);
        EtcdCall.Check(options, cancellationToken);

        return await ReadViewAsync(group, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The watch reads the group, then watches its members' keys from the read's revision and yields a view after each
    /// response of etcd that changes its members, at the revision of the response's last change. When etcd compacted
    /// the revision the watch would resume from, it reads the group again and yields the view when it differs.
    /// </remarks>
    public IAsyncEnumerable<MembershipView> WatchAsync(
        CoordinationKey group,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(group);
        EtcdCall.Check(options, cancellationToken);

        return WatchCoreAsync(group, cancellationToken);
    }

    /// <summary>
    /// Makes one attempt to join a group.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <param name="member">The member.</param>
    /// <param name="lease">The ID of the lease of the member's session.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the attempt is done, and its status, which a repeated attempt ignores.</returns>
    /// <exception cref="CoordinationException">A request failed.</exception>
    private async ValueTask<(bool Done, MembershipJoinStatus Status)> JoinOnceAsync(
        CoordinationKey group,
        Member member,
        long lease,
        CancellationToken cancellationToken
    )
    {
        var segment = KeySegment.FromString(member.NodeId);
        var name = Keys.ForOwnKey(group, EtcdKeys.Groups, segment);
        var marker = Keys.ForSession(group.Keyspace, member.Session.Value);
        var members = await ReadMembersAsync(group, cancellationToken).ConfigureAwait(false);

        var live = EtcdCompares.Present(marker);
        var compares = new List<EtcdCompare>(members.Kvs.Length + 2);
        compares.Add(live);
        var writes = new List<EtcdRequestOp>(members.Kvs.Length + 1);
        EtcdKeyValue? current = null;
        foreach (var entry in members.Kvs)
        {
            if (entry.Key is { } key && key.AsSpan().SequenceEqual(name))
            {
                current = entry;
            }
            else if (entry.Lease == lease && entry.Key is { } own)
            {
                var unchanged = EtcdCompares.Unchanged(own, entry.ModRevision);
                var delete = EtcdRecordRequests.Delete(own);
                compares.Add(unchanged);
                writes.Add(delete);
            }
        }

        if (current is not null && current.Lease != lease)
        {
            return (true, MembershipJoinStatus.NodeIdTaken);
        }

        var held = current is null
            ? EtcdCompares.Absent(name)
            : EtcdCompares.Unchanged(name, current.ModRevision);
        var value = WriteMember(group, member);
        var put = EtcdRecordRequests.Put(name, value, lease);
        compares.Add(held);
        writes.Add(put);

        var request = new EtcdTxnRequest
        {
            Compare = compares.ToArray(),
            Success = writes.ToArray(),
            Failure = [EtcdRecordRequests.Range(marker)],
        };
        var response = await Server.TxnBoundAsync(request, cancellationToken).ConfigureAwait(false);
        if (response is null)
        {
            return (true, MembershipJoinStatus.SessionEnded);
        }

        if (response.Succeeded)
        {
            return (true, MembershipJoinStatus.Joined);
        }

        return EtcdRecordRequests.FailureRangeOf(response).Kvs.Length == 0
            ? (true, MembershipJoinStatus.SessionEnded)
            : (false, MembershipJoinStatus.Joined);
    }

    /// <summary>
    /// Makes one attempt to leave a group.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <param name="lease">The ID of the lease of the leaving session.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>True when the attempt is done: it deleted the session's entries, or the group holds none.</returns>
    /// <exception cref="CoordinationException">A request failed.</exception>
    private async ValueTask<bool> LeaveOnceAsync(
        CoordinationKey group,
        long lease,
        CancellationToken cancellationToken
    )
    {
        var members = await ReadMembersAsync(group, cancellationToken).ConfigureAwait(false);

        var compares = new List<EtcdCompare>(members.Kvs.Length);
        var deletes = new List<EtcdRequestOp>(members.Kvs.Length);
        foreach (var entry in members.Kvs)
        {
            if (entry.Lease == lease && entry.Key is { } key)
            {
                var unchanged = EtcdCompares.Unchanged(key, entry.ModRevision);
                var delete = EtcdRecordRequests.Delete(key);
                compares.Add(unchanged);
                deletes.Add(delete);
            }
        }

        if (deletes.Count == 0)
        {
            return true;
        }

        var request = new EtcdTxnRequest
        {
            Compare = compares.ToArray(),
            Success = deletes.ToArray(),
        };
        var response = await Server.TxnAsync(request, cancellationToken).ConfigureAwait(false);

        return response.Succeeded;
    }

    /// <summary>
    /// Reads the keys of a group's members in one range.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The answer of etcd.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    private async ValueTask<EtcdRangeResponse> ReadMembersAsync(
        CoordinationKey group,
        CancellationToken cancellationToken
    )
    {
        var start = Keys.ForOwnKeys(group, EtcdKeys.Groups);
        var end = EtcdKeys.RangeEnd(start);
        var request = new EtcdRangeRequest { Key = start, RangeEnd = end };

        return await Server.RangeAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads the view of a group: its members, each with the session whose lease holds its key, at the revision of
    /// the read.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The view.</returns>
    /// <exception cref="CoordinationException">
    /// The request failed, or a member's key holds a value the provider didn't write.
    /// </exception>
    private async ValueTask<MembershipView> ReadViewAsync(
        CoordinationKey group,
        CancellationToken cancellationToken
    )
    {
        var response = await ReadMembersAsync(group, cancellationToken).ConfigureAwait(false);
        var revision = EtcdRecordRequests.RevisionOf(response.Header, false);

        return ToView(group, revision, response.Kvs);
    }

    /// <summary>
    /// Streams the views of a watch: the group at the start, then each view whose members differ from the last view's,
    /// kept from the changes of the members' keys, which a compaction makes it read again.
    /// </summary>
    /// <param name="group">The group to watch.</param>
    /// <param name="cancellationToken">The token that cancels the stream.</param>
    /// <returns>A stream of views.</returns>
    private async IAsyncEnumerable<MembershipView> WatchCoreAsync(
        CoordinationKey group,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var start = Keys.ForOwnKeys(group, EtcdKeys.Groups);
        var end = EtcdKeys.RangeEnd(start);
        var range = new EtcdWatchRange(start, end);
        MembershipView? last = null;

        while (true)
        {
            var read = await ReadMembersAsync(group, cancellationToken).ConfigureAwait(false);
            var revision = EtcdRecordRequests.RevisionOf(read.Header, false);

            // A key's name is the escaped segments' ASCII, so its Latin-1 text sorts as etcd sorts its bytes.
            var entries = new SortedDictionary<string, EtcdKeyValue>(StringComparer.Ordinal);
            foreach (var entry in read.Kvs)
            {
                if (entry.Key is { } key)
                {
                    var name = Encoding.Latin1.GetString(key);
                    entries[name] = entry;
                }
            }

            var view = ToView(group, revision, entries.Values);
            if (last is null || !HaveSameMembers(view, last))
            {
                last = view;
                yield return view;
            }

            var batches = Watches.WatchAsync(range, revision.Value + 1, cancellationToken);
            await foreach (var batch in batches.ConfigureAwait(false))
            {
                if (batch.IsCompacted)
                {
                    break;
                }

                var at = 0L;
                foreach (var change in batch.Events)
                {
                    if (change.Kv is not { Key: { } key } written)
                    {
                        continue;
                    }

                    var name = Encoding.Latin1.GetString(key);
                    if (change.IsDelete)
                    {
                        entries.Remove(name);
                    }
                    else
                    {
                        entries[name] = written;
                    }

                    at = written.ModRevision;
                }

                if (at < 1)
                {
                    continue;
                }

                var changed = new Revision(at);
                var next = ToView(group, changed, entries.Values);
                if (!HaveSameMembers(next, last))
                {
                    last = next;
                    yield return next;
                }
            }
        }
    }
}
