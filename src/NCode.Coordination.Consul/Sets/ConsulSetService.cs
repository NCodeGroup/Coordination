// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Globalization;
using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Sets;

/// <summary>
/// The sets of the Consul provider: each is one key that holds its number of members, and a key of its own for each
/// member, whose flags hold the member's deadline.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <exception cref="ArgumentNullException">The store is null.</exception>
// ADR-1015 rule 2, ADR-1040 rules 2 to 4 and 9, and ADR-1041 rules 6 and 7.
internal sealed class ConsulSetService(ConsulStore store) : ISetService
{
    /// <summary>
    /// Gets the message of the failure when an add finds the set full of live members.
    /// </summary>
    public static string FullMessage { get; } =
        string.Create(
            CultureInfo.InvariantCulture,
            $"A set holds at most {CoordinationLimits.MaxSetMembers:N0} live members."
        );

    /// <summary>
    /// Gets what the services of the primitives share.
    /// </summary>
    private ConsulStore Store { get; } = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>
    /// Gets the seam that sends the requests to Consul.
    /// </summary>
    private ConsulServer Server => Store.Server;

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

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the set's count and writes the member and the raised count in one transaction that holds
    /// only while the member is absent and the count unchanged; a member that exists is written again with its new
    /// deadline, leaving the count. A count of 10,000 reads the members: a member past its deadline is deleted in the
    /// transaction that adds the new one, and a set of 10,000 live members fails the add as <c>limit-exceeded</c>. Each
    /// attempt of an add to a full set reads all its members, up to 10,000 keys, with a consistent read, so the add
    /// costs up to <c>MaxConflictAttempts</c> such reads.
    /// </remarks>
    public async ValueTask<bool> AddAsync(
        CoordinationKey key,
        KeySegment member,
        TimeToLive timeToLive,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(timeToLive);
        ConsulCall.Check(options, cancellationToken);

        var keyspacePath = Keys.ForKeyspace(key.Keyspace);
        var memberPath = Keys.ForMember(key, ConsulKeys.Sets, member);
        var value = ConsulStates.WriteMember(key, member);
        var write = new ConsulExpiringWrite
        {
            KeyspacePath = keyspacePath,
            Path = memberPath,
            Value = value,
            TimeToLive = timeToLive,
        };
        var countPath = Keys.ForKey(key, ConsulKeys.Sets);
        var membersPath = Keys.ForMembers(key, ConsulKeys.Sets);
        var add = new ConsulSetAdd
        {
            Key = key,
            CountPath = countPath,
            MembersPath = membersPath,
            Member = write,
        };

        return await Conflicts
            .RunAsync(token => AddOnceAsync(add, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the member and, when it exists, deletes it and lowers the set's count in one transaction
    /// that holds only while neither changed. A member past its deadline is deleted too, and is not reported present.
    /// </remarks>
    public async ValueTask<bool> RemoveAsync(
        CoordinationKey key,
        KeySegment member,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(member);
        ConsulCall.Check(options, cancellationToken);

        var countPath = Keys.ForKey(key, ConsulKeys.Sets);
        var memberPath = Keys.ForMember(key, ConsulKeys.Sets, member);

        return await Conflicts
            .RunAsync(
                token => RemoveOnceAsync(key, countPath, memberPath, token),
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one consistent read of the set's members, which leaves out each member past its deadline.
    /// </remarks>
    public async ValueTask<ImmutableArray<KeySegment>> ListAsync(
        CoordinationKey key,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ConsulCall.Check(options, cancellationToken);

        var membersPath = Keys.ForMembers(key, ConsulKeys.Sets);
        var now = ConsulDeadline.Now(Time);
        var read = new ConsulRead { Recurse = true, Consistent = true };
        var found = await Server
            .ReadAsync(membersPath, read, cancellationToken)
            .ConfigureAwait(false);

        var members = ImmutableArray.CreateBuilder<KeySegment>(found.Entries.Length);
        foreach (var entry in found.Entries)
        {
            if (ConsulDeadline.IsPast(entry.Flags, now))
            {
                continue;
            }

            var member = ConsulStates.ReadMember(entry.Value);
            members.Add(member);
        }

        return members.ToImmutable();
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one transaction that deletes every member and the set's count; the sweep deletes the members'
    /// expiry entries.
    /// </remarks>
    public async ValueTask ClearAsync(
        CoordinationKey key,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ConsulCall.Check(options, cancellationToken);

        var membersPath = Keys.ForMembers(key, ConsulKeys.Sets);
        var countPath = Keys.ForKey(key, ConsulKeys.Sets);
        var members = ConsulOperations.DeleteTree(membersPath);
        var count = ConsulOperations.Delete(countPath);
        ConsulTxnKv[] operations = [members, count];

        await Store.TransactAsync(operations, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads the count that a set's key holds.
    /// </summary>
    /// <param name="stored">The set's key, or null when it is absent.</param>
    /// <returns>The set's number of members, which is 0 without a key.</returns>
    /// <exception cref="CoordinationException">The value isn't one the provider wrote.</exception>
    private static long CountOf(ConsulKvEntry? stored) =>
        stored is null ? 0 : ConsulStates.Read(stored.Value).Count;

    /// <summary>
    /// Makes one attempt to add a member to a set.
    /// </summary>
    /// <param name="add">The add.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the attempt decided, and whether the member was absent.</returns>
    /// <exception cref="CoordinationException">A request failed, or the set is full of live members.</exception>
    private async ValueTask<(bool Done, bool Added)> AddOnceAsync(
        ConsulSetAdd add,
        CancellationToken cancellationToken
    )
    {
        var now = ConsulDeadline.Now(Time);

        // The reads only choose the indexes that the transaction's checks name, so they need not be consistent.
        var read = new ConsulRead();
        var counted = await Server
            .ReadAsync(add.CountPath, read, cancellationToken)
            .ConfigureAwait(false);
        var countStored = counted.Entries.IsEmpty ? null : counted.Entries[0];
        var count = CountOf(countStored);
        if (count >= CoordinationLimits.MaxSetMembers)
        {
            return await AddToFullSetAsync(add, countStored, now, cancellationToken)
                .ConfigureAwait(false);
        }

        var member = add.Member;
        var deadline = ConsulDeadline.From(now, member.TimeToLive);
        var absent = ConsulOperations.CheckNotExists(member.Path);
        var unchanged = ConsulOperations.Unchanged(add.CountPath, countStored);
        var written = ConsulOperations.Set(member.Path, member.Value, deadline);
        var countValue = ConsulStates.WriteCount(add.Key, count + 1);
        var raised = ConsulOperations.Set(add.CountPath, countValue, 0);
        List<ConsulTxnKv> operations = [absent, unchanged, written, raised];
        var expiring = member.At(deadline);

        var failed = await TransactAsync(operations, expiring, cancellationToken)
            .ConfigureAwait(false);
        if (failed == ConsulStore.Applied)
        {
            return (true, true);
        }

        if (failed != 0)
        {
            return (false, false);
        }

        // The member exists: it is written again with its new deadline.
        var found = await Server
            .ReadAsync(member.Path, read, cancellationToken)
            .ConfigureAwait(false);
        if (found.Entries.IsEmpty)
        {
            return (false, false);
        }

        return await ReplaceAsync(member, found.Entries[0], now, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Makes one attempt to add a member to a set whose count is at the largest: the member's own key is written again
    /// when it exists, and otherwise a member past its deadline makes room for it.
    /// </summary>
    /// <param name="add">The add.</param>
    /// <param name="countStored">The set's key, as the attempt read it.</param>
    /// <param name="now">The instant that the attempt read, as Unix milliseconds.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the attempt decided, and whether the member was absent.</returns>
    /// <exception cref="CoordinationException">A request failed, or the set is full of live members.</exception>
    private async ValueTask<(bool Done, bool Added)> AddToFullSetAsync(
        ConsulSetAdd add,
        ConsulKvEntry? countStored,
        long now,
        CancellationToken cancellationToken
    )
    {
        // The read decides whether the set is full, which no later check confirms, so it is consistent.
        var read = new ConsulRead { Recurse = true, Consistent = true };
        var members = await Server
            .ReadAsync(add.MembersPath, read, cancellationToken)
            .ConfigureAwait(false);

        var member = add.Member;
        ConsulKvEntry? expired = null;
        foreach (var entry in members.Entries)
        {
            if (string.Equals(entry.Key, member.Path, StringComparison.Ordinal))
            {
                return await ReplaceAsync(member, entry, now, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (expired is null && ConsulDeadline.IsPast(entry.Flags, now))
            {
                expired = entry;
            }
        }

        if (expired?.Key is not { } expiredPath)
        {
            throw new CoordinationException(
                CoordinationErrorCodes.LimitExceeded,
                outcomeUnknown: false,
                FullMessage
            );
        }

        // The member past its deadline makes room: it leaves and the new member joins, so the count stays, and the
        // sweep deletes the leaving member's expiry entry.
        var deadline = ConsulDeadline.From(now, member.TimeToLive);
        var present = ConsulOperations.CheckIndex(expiredPath, expired.ModifyIndex);
        var absent = ConsulOperations.CheckNotExists(member.Path);
        var unchanged = ConsulOperations.Unchanged(add.CountPath, countStored);
        var leaving = ConsulOperations.Delete(expiredPath);
        var written = ConsulOperations.Set(member.Path, member.Value, deadline);
        List<ConsulTxnKv> operations = [present, absent, unchanged, leaving, written];
        var expiring = member.At(deadline);

        var failed = await TransactAsync(operations, expiring, cancellationToken)
            .ConfigureAwait(false);

        return (failed == ConsulStore.Applied, true);
    }

    /// <summary>
    /// Makes one attempt to write a member that exists again with its new deadline, which leaves the set's count.
    /// </summary>
    /// <param name="member">The write of the member's key.</param>
    /// <param name="stored">The member's key as the attempt read it.</param>
    /// <param name="now">The instant that the attempt read, as Unix milliseconds.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>
    /// Whether the write held, and whether the member was absent: true for one past its deadline, which the write
    /// replaces.
    /// </returns>
    /// <exception cref="CoordinationException">The request failed, or Consul refused the write.</exception>
    private async ValueTask<(bool Done, bool Added)> ReplaceAsync(
        ConsulExpiringWrite member,
        ConsulKvEntry stored,
        long now,
        CancellationToken cancellationToken
    )
    {
        var live = !ConsulDeadline.IsPast(stored.Flags, now);
        // The check holds for a member past its deadline too, which the write replaces in place: a delete-cas would
        // apply for a member that the sweep already deleted, whose count it already lowered.
        var guard = ConsulOperations.CheckIndex(member.Path, stored.ModifyIndex);
        var deadline = ConsulDeadline.From(now, member.TimeToLive);
        var written = ConsulOperations.Set(member.Path, member.Value, deadline);
        List<ConsulTxnKv> operations = [guard, written];
        var expiring = member.At(deadline);

        var failed = await TransactAsync(operations, expiring, cancellationToken)
            .ConfigureAwait(false);

        return (failed == ConsulStore.Applied, !live);
    }

    /// <summary>
    /// Makes one attempt to remove a member from a set.
    /// </summary>
    /// <param name="key">The key of the set.</param>
    /// <param name="countPath">The path of the set's key.</param>
    /// <param name="memberPath">The path of the member's key.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the attempt decided, and whether the member was present before its deadline.</returns>
    /// <exception cref="CoordinationException">A request failed.</exception>
    private async ValueTask<(bool Done, bool Removed)> RemoveOnceAsync(
        CoordinationKey key,
        string countPath,
        string memberPath,
        CancellationToken cancellationToken
    )
    {
        var now = ConsulDeadline.Now(Time);

        // An absent member decides the outcome with no later check to confirm it, so its read is consistent.
        var consistent = new ConsulRead { Consistent = true };
        var found = await Server
            .ReadAsync(memberPath, consistent, cancellationToken)
            .ConfigureAwait(false);
        if (found.Entries.IsEmpty)
        {
            return (true, false);
        }

        var stored = found.Entries[0];
        var read = new ConsulRead();
        var counted = await Server
            .ReadAsync(countPath, read, cancellationToken)
            .ConfigureAwait(false);
        var countStored = counted.Entries.IsEmpty ? null : counted.Entries[0];
        var count = CountOf(countStored);
        var lowered = count > 0 ? count - 1 : 0;
        var countValue = ConsulStates.WriteCount(key, lowered);

        // A delete-cas of a key that is already gone applies, so the member's own check comes before its delete: a
        // second remove of the member that finds it gone would otherwise lower the count again and report it present.
        var present = ConsulOperations.CheckIndex(memberPath, stored.ModifyIndex);
        var unchanged = ConsulOperations.Unchanged(countPath, countStored);
        var leaving = ConsulOperations.Delete(memberPath);
        var written = ConsulOperations.Set(countPath, countValue, 0);
        ConsulTxnKv[] operations = [present, unchanged, leaving, written];

        var failed = await Store.TransactAsync(operations, cancellationToken).ConfigureAwait(false);

        return (failed == ConsulStore.Applied, !ConsulDeadline.IsPast(stored.Flags, now));
    }

    /// <summary>
    /// Sends a transaction that writes a member's key, with the member's expiry entry, and records the keyspace's
    /// registration once it is applied.
    /// </summary>
    /// <param name="operations">The operations: the checks first, then the writes.</param>
    /// <param name="expiring">The member's key, its keyspace and its deadline.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>-1 when the transaction was applied, or else the position of the check that failed.</returns>
    /// <exception cref="CoordinationException">The request failed, or Consul refused a write.</exception>
    private async ValueTask<int> TransactAsync(
        List<ConsulTxnKv> operations,
        ConsulExpiringKey expiring,
        CancellationToken cancellationToken
    )
    {
        Expiry.AddEntries(operations, expiring);

        var failed = await Store.TransactAsync(operations, cancellationToken).ConfigureAwait(false);
        if (failed == ConsulStore.Applied)
        {
            Expiry.MarkRegistered(expiring.KeyspacePath);
        }

        return failed;
    }
}
