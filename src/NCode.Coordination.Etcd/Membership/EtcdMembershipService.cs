// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Records;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Sessions;
using NCode.Coordination.Etcd.Values;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Membership;

/// <summary>
/// The membership of the etcd provider: each member is a key under the group's name, for its node id, that holds its
/// address and metadata and is attached to its session's lease, so etcd deletes it when the session ends.
/// </summary>
/// <param name="server">The seam to etcd.</param>
/// <param name="keys">The key encoding under the provider's prefix.</param>
/// <param name="conflicts">The loop that repeats an attempt that another writer's change stopped.</param>
/// <param name="polling">The reads that a watch repeats.</param>
/// <exception cref="ArgumentNullException">The server, the keys, the conflicts or the polling is null.</exception>
// ADR-1013 rule 2, ADR-1048 rule 4 and ADR-1050 rules 3 and 8.
internal sealed class EtcdMembershipService(
    EtcdServer server,
    EtcdKeys keys,
    EtcdConflicts conflicts,
    EtcdPolling polling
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
    /// Determines whether two reads of a group hold the same keys at the same modification revisions, and so the same
    /// values.
    /// </summary>
    /// <param name="first">The keys of the first read.</param>
    /// <param name="second">The keys of the second read.</param>
    /// <returns>True when each key of one has the name and modification revision of the other's.</returns>
    private static bool HaveSameEntries(EtcdKeyValue[] first, EtcdKeyValue[] second)
    {
        if (first.Length != second.Length)
        {
            return false;
        }

        for (var index = 0; index < first.Length; index++)
        {
            var one = first[index];
            var other = second[index];
            if (one.ModRevision != other.ModRevision || !one.Key.AsSpan().SequenceEqual(other.Key))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Reads the view of a group from a range of its members' keys: its members, each with the session whose lease
    /// holds its key, at the revision of the range.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <param name="response">The range of the members' keys.</param>
    /// <returns>The view.</returns>
    /// <exception cref="CoordinationException">
    /// The range holds no revision, or a member's key holds a value the provider didn't write.
    /// </exception>
    private static MembershipView ToView(CoordinationKey group, EtcdRangeResponse response)
    {
        var revision = EtcdRecordRequests.RevisionOf(response.Header, false);

        var members = new List<Member>(response.Kvs.Length);
        foreach (var entry in response.Kvs)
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
    /// Gets the reads that a watch repeats.
    /// </summary>
    private EtcdPolling Polling { get; } =
        polling ?? throw new ArgumentNullException(nameof(polling));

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

        try
        {
            return await Conflicts
                .RunAsync(token => JoinOnceAsync(group, member, lease, token), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (EtcdLeaseNotFoundException)
        {
            return MembershipJoinStatus.SessionEnded;
        }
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
    /// The watch reads the group at once and then every <see cref="EtcdPolling.Interval"/>, and yields each view whose
    /// members differ from the last view's, so it may skip a change that a later one undid between two reads.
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
        var response = await Server.TxnAsync(request, cancellationToken).ConfigureAwait(false);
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
    /// <returns>Whether the attempt is done, and whether it deleted an entry.</returns>
    /// <exception cref="CoordinationException">A request failed.</exception>
    private async ValueTask<(bool Done, bool Left)> LeaveOnceAsync(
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
            return (true, false);
        }

        var request = new EtcdTxnRequest
        {
            Compare = compares.ToArray(),
            Success = deletes.ToArray(),
        };
        var response = await Server.TxnAsync(request, cancellationToken).ConfigureAwait(false);

        return (response.Succeeded, response.Succeeded);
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

        return ToView(group, response);
    }

    /// <summary>
    /// Streams the views of a watch: the group at the start, then each view whose members differ from the last view's.
    /// A read whose keys and their modification revisions are the last read's holds the same members, so the watch
    /// decodes no value of it.
    /// </summary>
    /// <param name="group">The group to watch.</param>
    /// <param name="cancellationToken">The token that cancels the stream.</param>
    /// <returns>A stream of views.</returns>
    private async IAsyncEnumerable<MembershipView> WatchCoreAsync(
        CoordinationKey group,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var read = await ReadMembersAsync(group, cancellationToken).ConfigureAwait(false);
        var last = ToView(group, read);
        yield return last;

        while (true)
        {
            await Polling.DelayAsync(cancellationToken).ConfigureAwait(false);

            var next = await ReadMembersAsync(group, cancellationToken).ConfigureAwait(false);
            if (HaveSameEntries(next.Kvs, read.Kvs))
            {
                continue;
            }

            read = next;
            var view = ToView(group, next);
            if (!HaveSameMembers(view, last))
            {
                last = view;
                yield return view;
            }
        }
    }
}
