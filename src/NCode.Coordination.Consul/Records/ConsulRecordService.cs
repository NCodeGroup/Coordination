// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Sessions;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Records;

/// <summary>
/// The records of the Consul provider: each is one key whose value holds its key and bytes, whose modify index is its
/// revision, whose flags hold a time to live's deadline, which every read honors, and which a session locks when the
/// record is bound to it, so Consul deletes it when the session ends.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <exception cref="ArgumentNullException">The store is null.</exception>
// ADR-1014 rules 1 to 3, ADR-1040 rules 1 to 4, ADR-1041 rules 3 to 8 and ADR-1042 rule 3.
internal sealed class ConsulRecordService(ConsulStore store) : IRecordService
{
    /// <summary>
    /// The most operations of a record's write: the session's check, the key's check, the release of another
    /// session's lock, the write, the expiry entry and the keyspace's registration.
    /// </summary>
    private const int WriteOperations = 6;

    /// <summary>
    /// The message of the failure when a listing is given a continuation token that the provider didn't issue.
    /// </summary>
    public const string ForeignTokenMessage =
        "The continuation token was not issued by the Consul provider's listing of records.";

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
    /// The operation is one transaction that checks the key is absent and writes it, with its expiry entry and the
    /// keyspace's registration for a time to live. When the key exists, a consistent read decides: a live record is a
    /// conflict, a record past its deadline is replaced in a transaction that deletes it by the index read and writes
    /// the new one, and a key that is gone repeats the attempt. A record bound to a session is a key that the session
    /// locks, in a transaction that first checks that the session holds its marker key; a session that has ended, or
    /// that the provider never issued in the key's keyspace, is session ended.
    /// </remarks>
    public async ValueTask<RecordWriteResult> CreateAsync(
        CoordinationKey key,
        ReadOnlyMemory<byte> value,
        RecordLifetime lifetime,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(lifetime);
        ConsulCall.CheckValue(value, nameof(value));
        ConsulCall.Check(options, cancellationToken);

        var write = CreateWrite(key, value, lifetime);
        if (write is null)
        {
            return RecordWriteResult.SessionEnded;
        }

        return await Conflicts
            .RunAsync(token => CreateOnceAsync(write, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one consistent read of the record's key, which is not found when the key is absent or past its
    /// deadline.
    /// </remarks>
    public async ValueTask<StoredRecord?> ReadAsync(
        CoordinationKey key,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ConsulCall.Check(options, cancellationToken);

        var path = Keys.ForKey(key, ConsulKeys.Records);
        var now = ConsulDeadline.Now(Time);
        var stored = await Store.ReadLiveAsync(path, now, cancellationToken).ConfigureAwait(false);
        if (stored is null)
        {
            return null;
        }

        return ConsulRecords.RecordOf(key.Keyspace, stored);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the record's key consistently, which is not found when the key is absent or past its
    /// deadline, and compares its modify index with the expected revision. When they match, one transaction checks the
    /// index and writes the new value, with its expiry entry and the keyspace's registration for a time to live; a
    /// failed check repeats the attempt. A record bound to a session is a key that the session locks, in a
    /// transaction that first checks that the session holds its marker key, and a write that takes a record off
    /// another session releases that session's lock; a session that has ended, or that the provider never issued in
    /// the key's keyspace, is session ended.
    /// </remarks>
    public async ValueTask<RecordWriteResult> CompareAndSwapAsync(
        CoordinationKey key,
        Revision expected,
        ReadOnlyMemory<byte> value,
        RecordLifetime lifetime,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(lifetime);
        ConsulCall.CheckValue(value, nameof(value));
        ConsulCall.Check(options, cancellationToken);

        var write = CreateWrite(key, value, lifetime);
        if (write is null)
        {
            return RecordWriteResult.SessionEnded;
        }

        return await Conflicts
            .RunAsync(token => SwapOnceAsync(write, expected, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the record's key consistently, which is not found when the key is absent or past its
    /// deadline, and compares its modify index with the expected revision. When they match, one transaction checks the
    /// index and deletes the key; a failed check repeats the attempt. The sweep deletes the record's expiry entry.
    /// </remarks>
    public async ValueTask<RecordDeleteStatus> CompareAndDeleteAsync(
        CoordinationKey key,
        Revision expected,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(expected);
        ConsulCall.Check(options, cancellationToken);

        var path = Keys.ForKey(key, ConsulKeys.Records);

        return await Conflicts
            .RunAsync(token => DeleteOnceAsync(path, expected, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the record's key consistently, which is null when the key is absent or past its deadline,
    /// and reads the record from its value. One transaction then checks the key's index and deletes the key; a failed
    /// check repeats the attempt. The sweep deletes the record's expiry entry.
    /// </remarks>
    public async ValueTask<StoredRecord?> TakeAsync(
        CoordinationKey key,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ConsulCall.Check(options, cancellationToken);

        var path = Keys.ForKey(key, ConsulKeys.Records);

        return await Conflicts
            .RunAsync(token => TakeOnceAsync(key, path, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one consistent recursive read of the prefix's path, which leaves out each record past its
    /// deadline. Each page reads every record under the prefix, so <c>MaxResponseBytes</c>, the largest response the
    /// provider reads, must hold them all. The records sort by the digest of their path, and a page's token is the
    /// last digest it lists when more follow.
    /// </remarks>
    /// <exception cref="ArgumentException">The page's continuation token is not one the provider issued.</exception>
    public async ValueTask<RecordPage> ListAsync(
        CoordinationKey prefix,
        RecordPageRequest page,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(prefix);
        ArgumentNullException.ThrowIfNull(page);
        ConsulCall.Check(options, cancellationToken);

        // An opaque token that no listing gave is an invalid argument, never a listing that starts again.
        var after = page.ContinuationToken;
        if (after is not null && !ConsulRecords.IsToken(after))
        {
            throw new ArgumentException(ForeignTokenMessage, nameof(page));
        }

        // A prefix's partition depth doesn't narrow a listing.
        var unpartitioned = prefix with { PartitionDepth = 0 };
        var path = Keys.ForKey(unpartitioned, ConsulKeys.Records);
        var now = ConsulDeadline.Now(Time);
        var read = new ConsulRead { Recurse = true, Consistent = true };
        var found = await Server.ReadAsync(path, read, cancellationToken).ConfigureAwait(false);
        var listing = new ConsulRecordListing
        {
            Keyspace = prefix.Keyspace,
            Now = now,
            Limit = page.Limit,
            After = after,
        };

        return ConsulRecords.PageOf(found, listing);
    }

    /// <summary>
    /// Makes the write of a record's key.
    /// </summary>
    /// <param name="key">The key of the record.</param>
    /// <param name="value">The value of the record.</param>
    /// <param name="lifetime">How long the record lasts.</param>
    /// <returns>
    /// The write, which holds a copy of the value, or null when the lifetime binds the record to a session that the
    /// provider never issued in the key's keyspace, which has ended.
    /// </returns>
    private ConsulRecordWrite? CreateWrite(
        CoordinationKey key,
        ReadOnlyMemory<byte> value,
        RecordLifetime lifetime
    )
    {
        string? session = null;
        string? marker = null;
        if (lifetime.Session is { } bound)
        {
            if (!ConsulSessionIds.TryParse(bound, key.Keyspace, out session))
            {
                return null;
            }

            marker = Keys.ForSession(key.Keyspace, session);
        }

        var keyspacePath = Keys.ForKeyspace(key.Keyspace);
        var path = Keys.ForKey(key, ConsulKeys.Records);
        var envelope = ConsulStates.WriteRecord(key, value);

        return new ConsulRecordWrite
        {
            KeyspacePath = keyspacePath,
            Path = path,
            Value = envelope,
            TimeToLive = lifetime.TimeToLive,
            Session = session,
            Marker = marker,
        };
    }

    /// <summary>
    /// Makes one attempt to create a record.
    /// </summary>
    /// <param name="write">The write of the record's key.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the attempt decided, and the result.</returns>
    /// <exception cref="CoordinationException">A request failed.</exception>
    private async ValueTask<(bool Done, RecordWriteResult Result)> CreateOnceAsync(
        ConsulRecordWrite write,
        CancellationToken cancellationToken
    )
    {
        var now = ConsulDeadline.Now(Time);
        var created = await WriteAsync(write, null, now, cancellationToken).ConfigureAwait(false);
        if (created is not null)
        {
            return (true, created);
        }

        // The key exists: a record before its deadline is a conflict, and one past it is replaced.
        var stored = await Store.ReadKeyAsync(write.Path, cancellationToken).ConfigureAwait(false);
        if (stored is null)
        {
            return (false, RecordWriteResult.Conflict);
        }

        if (!ConsulDeadline.IsPast(stored.Flags, now))
        {
            return (true, RecordWriteResult.Conflict);
        }

        var replaced = await WriteAsync(write, stored, now, cancellationToken)
            .ConfigureAwait(false);

        return (replaced is not null, replaced ?? RecordWriteResult.Conflict);
    }

    /// <summary>
    /// Makes one attempt to replace a record that has the expected revision.
    /// </summary>
    /// <param name="write">The write of the record's key.</param>
    /// <param name="expected">The revision the record must have.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the attempt decided, and the result.</returns>
    /// <exception cref="CoordinationException">A request failed.</exception>
    private async ValueTask<(bool Done, RecordWriteResult Result)> SwapOnceAsync(
        ConsulRecordWrite write,
        Revision expected,
        CancellationToken cancellationToken
    )
    {
        var now = ConsulDeadline.Now(Time);
        var stored = await Store
            .ReadLiveAsync(write.Path, now, cancellationToken)
            .ConfigureAwait(false);
        if (stored is null)
        {
            return (true, RecordWriteResult.NotFound);
        }

        if (!IsAt(stored, expected))
        {
            return (true, RecordWriteResult.Conflict);
        }

        var written = await WriteAsync(write, stored, now, cancellationToken).ConfigureAwait(false);

        return (written is not null, written ?? RecordWriteResult.Conflict);
    }

    /// <summary>
    /// Returns whether a record's key is at the expected revision.
    /// </summary>
    /// <param name="stored">The key as a read found it.</param>
    /// <param name="expected">The revision the record must have.</param>
    /// <returns>True when the key's modify index is the revision.</returns>
    private static bool IsAt(ConsulKvEntry stored, Revision expected) =>
        stored.ModifyIndex == (ulong)expected.Value;

    /// <summary>
    /// Makes one attempt to delete a record that has the expected revision.
    /// </summary>
    /// <param name="path">The path of the record's key.</param>
    /// <param name="expected">The revision the record must have.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the attempt decided, and the status.</returns>
    /// <exception cref="CoordinationException">A request failed.</exception>
    private async ValueTask<(bool Done, RecordDeleteStatus Result)> DeleteOnceAsync(
        string path,
        Revision expected,
        CancellationToken cancellationToken
    )
    {
        var now = ConsulDeadline.Now(Time);
        var stored = await Store.ReadLiveAsync(path, now, cancellationToken).ConfigureAwait(false);
        if (stored is null)
        {
            return (true, RecordDeleteStatus.NotFound);
        }

        if (!IsAt(stored, expected))
        {
            return (true, RecordDeleteStatus.Conflict);
        }

        var deleted = await DeleteAsync(path, stored, cancellationToken).ConfigureAwait(false);

        return (deleted, RecordDeleteStatus.Deleted);
    }

    /// <summary>
    /// Makes one attempt to read a record and delete it.
    /// </summary>
    /// <param name="key">The key of the record.</param>
    /// <param name="path">The path of the record's key.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the attempt decided, and the record, or null when it is absent or past its deadline.</returns>
    /// <exception cref="CoordinationException">
    /// A request failed, or the key's value isn't one the provider wrote, in which case nothing is deleted.
    /// </exception>
    private async ValueTask<(bool Done, StoredRecord? Result)> TakeOnceAsync(
        CoordinationKey key,
        string path,
        CancellationToken cancellationToken
    )
    {
        var now = ConsulDeadline.Now(Time);
        var stored = await Store.ReadLiveAsync(path, now, cancellationToken).ConfigureAwait(false);
        if (stored is null)
        {
            return (true, null);
        }

        // The record is read from its value before the delete, so a value the provider didn't write fails with
        // nothing deleted.
        var record = ConsulRecords.RecordOf(key.Keyspace, stored);
        var deleted = await DeleteAsync(path, stored, cancellationToken).ConfigureAwait(false);

        return (deleted, record);
    }

    /// <summary>
    /// Sends the transaction that deletes a record's key while it is as a read found it.
    /// </summary>
    /// <param name="path">The path of the record's key.</param>
    /// <param name="stored">The key as the attempt read it.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>True when the transaction was applied, and false when the key's check failed.</returns>
    /// <exception cref="CoordinationException">The request failed, or Consul refused the delete.</exception>
    private async ValueTask<bool> DeleteAsync(
        string path,
        ConsulKvEntry stored,
        CancellationToken cancellationToken
    )
    {
        // A delete-cas of a key that is already gone applies, so the key's own check comes before its delete: a record
        // deleted since the read would otherwise be reported deleted, or taken, a second time.
        var present = ConsulOperations.CheckIndex(path, stored.ModifyIndex);
        var delete = ConsulOperations.Delete(path);
        ConsulTxnKv[] operations = [present, delete];

        var failed = await Store.TransactAsync(operations, cancellationToken).ConfigureAwait(false);

        return failed == ConsulStore.Applied;
    }

    /// <summary>
    /// Sends a transaction that writes a record's key while it is as a read found it, with the record's expiry entry
    /// and the keyspace's registration when it has a time to live. A record bound to a session is locked by it, after
    /// a check that the session holds its marker key, and a key that another session holds is released from it.
    /// </summary>
    /// <param name="write">The write of the record's key.</param>
    /// <param name="stored">
    /// The key as the attempt read it, which the write replaces by its index when it is past its deadline and otherwise
    /// writes only at that index; or null for a key that must be absent.
    /// </param>
    /// <param name="now">The instant that the attempt read, as Unix milliseconds.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>
    /// The written result when the transaction was applied, session ended when the session's check failed, a conflict
    /// when Consul refused the session's lock, or null when the key's check failed.
    /// </returns>
    /// <exception cref="CoordinationException">
    /// The request failed, Consul refused a write, or the answer named no index for an applied write.
    /// </exception>
    private async ValueTask<RecordWriteResult?> WriteAsync(
        ConsulRecordWrite write,
        ConsulKvEntry? stored,
        long now,
        CancellationToken cancellationToken
    )
    {
        ulong deadline = 0;
        string? keyspacePath = null;
        if (write.TimeToLive is { } timeToLive)
        {
            deadline = ConsulDeadline.From(now, timeToLive);
            keyspacePath = write.KeyspacePath;
        }

        List<ConsulTxnKv> operations = new(WriteOperations);
        if (write is { Session: { } session, Marker: { } marker })
        {
            var holds = ConsulOperations.CheckSession(marker, session);
            operations.Add(holds);
        }

        var guard = GuardOf(write.Path, stored, now);
        operations.Add(guard);
        var set = ConsulOperations.Set(write.Path, write.Value, deadline);
        var writes = WritesOf(set, write.Session, stored?.Session);
        foreach (var item in writes)
        {
            operations.Add(item);
        }

        if (keyspacePath is not null)
        {
            var expiring = new ConsulExpiringKey(keyspacePath, write.Path, deadline);
            Expiry.AddEntries(operations, expiring);
        }

        var (failed, index) = await Store
            .TransactWritingAsync(operations, keyspacePath, cancellationToken)
            .ConfigureAwait(false);

        return failed switch
        {
            ConsulStore.Applied => ConsulRecords.WrittenAt(index),
            ConsulStore.LockRefused => RecordWriteResult.Conflict,
            0 when write.Session is not null => RecordWriteResult.SessionEnded,
            _ => null,
        };
    }

    /// <summary>
    /// Makes the writes of a record's key: a lock by the record's session, or the <c>set</c> for a record bound to no
    /// session, after the release of the lock of another session that holds the key, which a write without it would
    /// keep. A release alone writes the value of a record that leaves its session for none.
    /// </summary>
    /// <param name="set">The <c>set</c> of the record's key, value and flags.</param>
    /// <param name="session">The ID in Consul of the session that the record is bound to, or null for none.</param>
    /// <param name="heldBy">The ID in Consul of the session that holds the key, or null when none does.</param>
    /// <returns>The writes, in the order the transaction sends them: one or two.</returns>
    private static ConsulTxnKv[] WritesOf(ConsulTxnKv set, string? session, string? heldBy)
    {
        if (heldBy is { } holder && !string.Equals(holder, session, StringComparison.Ordinal))
        {
            var unlock = ConsulOperations.Unlock(set, holder);
            if (session is null)
            {
                return [unlock];
            }

            var relock = ConsulOperations.Lock(set, session);

            return [unlock, relock];
        }

        if (session is null)
        {
            return [set];
        }

        var locked = ConsulOperations.Lock(set, session);

        return [locked];
    }

    /// <summary>
    /// Creates the check that guards the write of a record's key, so the key is as the attempt read it.
    /// </summary>
    /// <param name="path">The path of the record's key.</param>
    /// <param name="stored">The key as the attempt read it, or null when it was absent.</param>
    /// <param name="now">The instant that the attempt read, as Unix milliseconds.</param>
    /// <returns>
    /// A <c>check-not-exists</c> for an absent key, a <c>delete-cas</c> of a key past its deadline, which the write
    /// replaces, and a <c>check-index</c> of a live key.
    /// </returns>
    private static ConsulTxnKv GuardOf(string path, ConsulKvEntry? stored, long now)
    {
        if (stored is null)
        {
            return ConsulOperations.CheckNotExists(path);
        }

        var live = !ConsulDeadline.IsPast(stored.Flags, now);

        return ConsulOperations.Guard(path, stored, live);
    }
}
