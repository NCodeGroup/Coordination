// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Records;

/// <summary>
/// The records of the Consul provider: each is one key whose value holds its key and bytes, whose modify index is its
/// revision and whose flags hold a time to live's deadline, which every read honors.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <exception cref="ArgumentNullException">The store is null.</exception>
// ADR-1014 rules 1 to 3, ADR-1040 rules 1 to 4 and ADR-1041 rules 3 to 7.
internal sealed class ConsulRecordService(ConsulStore store) : IRecordService
{
    /// <summary>
    /// The message of the failure when a record is bound to a session.
    /// </summary>
    public const string SessionMessage =
        "The Consul provider doesn't bind records to sessions yet: its story under https://github.com/NCodeGroup/Coordination/issues/77 hasn't landed.";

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
    /// the new one, and a key that is gone repeats the attempt. A record bound to a session fails as
    /// <c>unsupported</c>.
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
        RefuseSession(lifetime);

        var write = CreateWrite(key, value, lifetime);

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
        var stored = await ReadLiveAsync(path, now, cancellationToken).ConfigureAwait(false);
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
    /// failed check repeats the attempt. A record bound to a session fails as <c>unsupported</c>.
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
        RefuseSession(lifetime);

        var write = CreateWrite(key, value, lifetime);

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
    /// Refuses a lifetime that binds a record to a session.
    /// </summary>
    /// <param name="lifetime">The lifetime.</param>
    /// <exception cref="CoordinationException">
    /// The lifetime holds a session: <c>unsupported</c> with the outcome known.
    /// </exception>
    private static void RefuseSession(RecordLifetime lifetime)
    {
        if (lifetime.Session is not null)
        {
            throw new CoordinationException(
                CoordinationErrorCodes.Unsupported,
                outcomeUnknown: false,
                SessionMessage
            );
        }
    }

    /// <summary>
    /// Makes the write of a record's key.
    /// </summary>
    /// <param name="key">The key of the record.</param>
    /// <param name="value">The value of the record.</param>
    /// <param name="lifetime">How long the record lasts.</param>
    /// <returns>The write, which holds a copy of the value.</returns>
    private ConsulRecordWrite CreateWrite(
        CoordinationKey key,
        ReadOnlyMemory<byte> value,
        RecordLifetime lifetime
    )
    {
        var keyspacePath = Keys.ForKeyspace(key.Keyspace);
        var path = Keys.ForKey(key, ConsulKeys.Records);
        var envelope = ConsulStates.WriteRecord(key, value);

        return new ConsulRecordWrite
        {
            KeyspacePath = keyspacePath,
            Path = path,
            Value = envelope,
            TimeToLive = lifetime.TimeToLive,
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
        var absent = ConsulOperations.CheckNotExists(write.Path);
        var created = await WriteAsync(write, absent, now, cancellationToken).ConfigureAwait(false);
        if (created is not null)
        {
            return (true, created);
        }

        // The key exists: a record before its deadline is a conflict, and one past it is replaced.
        var stored = await ReadKeyAsync(write.Path, cancellationToken).ConfigureAwait(false);
        if (stored is null)
        {
            return (false, RecordWriteResult.Conflict);
        }

        if (!ConsulDeadline.IsPast(stored.Flags, now))
        {
            return (true, RecordWriteResult.Conflict);
        }

        var guard = ConsulOperations.Guard(write.Path, stored, live: false);
        var replaced = await WriteAsync(write, guard, now, cancellationToken).ConfigureAwait(false);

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
        var stored = await ReadLiveAsync(write.Path, now, cancellationToken).ConfigureAwait(false);
        if (stored is null)
        {
            return (true, RecordWriteResult.NotFound);
        }

        if (!IsAt(stored, expected))
        {
            return (true, RecordWriteResult.Conflict);
        }

        var unchanged = ConsulOperations.CheckIndex(write.Path, stored.ModifyIndex);
        var written = await WriteAsync(write, unchanged, now, cancellationToken)
            .ConfigureAwait(false);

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
        var stored = await ReadLiveAsync(path, now, cancellationToken).ConfigureAwait(false);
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
        var stored = await ReadLiveAsync(path, now, cancellationToken).ConfigureAwait(false);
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
    /// Reads a record's key consistently.
    /// </summary>
    /// <param name="path">The path of the record's key.</param>
    /// <param name="now">The instant that the attempt read, as Unix milliseconds.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The key, or null when it is absent or past its deadline.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    private async ValueTask<ConsulKvEntry?> ReadLiveAsync(
        string path,
        long now,
        CancellationToken cancellationToken
    )
    {
        var stored = await ReadKeyAsync(path, cancellationToken).ConfigureAwait(false);
        if (stored is null)
        {
            return null;
        }

        return ConsulDeadline.IsPast(stored.Flags, now) ? null : stored;
    }

    /// <summary>
    /// Reads a record's key consistently.
    /// </summary>
    /// <param name="path">The path of the record's key.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The key, or null when it is absent.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    private async ValueTask<ConsulKvEntry?> ReadKeyAsync(
        string path,
        CancellationToken cancellationToken
    )
    {
        var read = new ConsulRead { Consistent = true };
        var found = await Server.ReadAsync(path, read, cancellationToken).ConfigureAwait(false);

        return found.Entries.IsEmpty ? null : found.Entries[0];
    }

    /// <summary>
    /// Sends a transaction that writes a record's key behind a check, with the record's expiry entry and the keyspace's
    /// registration when it has a time to live.
    /// </summary>
    /// <param name="write">The write of the record's key.</param>
    /// <param name="check">The check that the write holds behind.</param>
    /// <param name="now">The instant that the attempt read, as Unix milliseconds.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The written result when the transaction was applied, or null when the check failed.</returns>
    /// <exception cref="CoordinationException">
    /// The request failed, Consul refused a write, or the answer named no index for an applied write.
    /// </exception>
    private async ValueTask<RecordWriteResult?> WriteAsync(
        ConsulRecordWrite write,
        ConsulTxnKv check,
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

        var set = ConsulOperations.Set(write.Path, write.Value, deadline);
        List<ConsulTxnKv> operations = [check, set];
        if (keyspacePath is not null)
        {
            var expiring = new ConsulExpiringKey(keyspacePath, write.Path, deadline);
            Expiry.AddEntries(operations, expiring);
        }

        var (failed, index) = await Store
            .TransactWritingAsync(operations, keyspacePath, cancellationToken)
            .ConfigureAwait(false);

        return failed == ConsulStore.Applied ? ConsulRecords.WrittenAt(index) : null;
    }
}
