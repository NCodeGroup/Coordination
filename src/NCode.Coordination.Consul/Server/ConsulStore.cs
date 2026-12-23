// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Server;

/// <summary>
/// What the services of the primitives share: the seam to Consul, the key encoding, the expiry index, the clock of the
/// deadlines and the loop that repeats an attempt; the sending of their transactions, whose checks come first; their
/// consistent reads of one key; and the creation of a key with a deadline that no live key holds.
/// </summary>
// ADR-1040 rules 2 to 4, and ADR-1041 rules 6 and 7.
internal sealed class ConsulStore
{
    /// <summary>
    /// What a send of a transaction returns when Consul applied it, in place of a failed check's position.
    /// </summary>
    public const int Applied = -1;

    /// <summary>
    /// What a send of a transaction returns when Consul refused a lock after each check passed, since another session
    /// holds the key or a lock delay keeps it free, in place of a failed check's position.
    /// </summary>
    public const int LockRefused = -2;

    /// <summary>
    /// The message of the failure of a transaction whose write Consul refused after each of its checks passed.
    /// </summary>
    public const string RefusedMessage =
        "Consul refused a write of the transaction after each of its checks passed, so the transaction wrote nothing.";

    /// <summary>
    /// Gets the seam that sends the requests to Consul.
    /// </summary>
    public required ConsulServer Server { get; init; }

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    public required ConsulKeys Keys { get; init; }

    /// <summary>
    /// Gets the index that records the expiry of the keys that carry a deadline.
    /// </summary>
    public required ConsulExpiryIndex Expiry { get; init; }

    /// <summary>
    /// Gets the clock that the deadlines are measured on.
    /// </summary>
    public required TimeProvider Time { get; init; }

    /// <summary>
    /// Gets the loop that repeats an attempt that another writer's change stopped.
    /// </summary>
    public required ConsulConflicts Conflicts { get; init; }

    /// <summary>
    /// Sends a transaction whose first operations are its checks, and finds which check failed when Consul rolled it
    /// back.
    /// </summary>
    /// <param name="operations">
    /// The operations: the checks first, each a <c>check-session</c>, a <c>check-not-exists</c>, a <c>check-index</c>
    /// or a <c>delete-cas</c>, then the writes, the first of which is none of these.
    /// </param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>
    /// -1 when Consul applied the transaction, -2 when it refused a lock after each check passed, or else the position
    /// of the first check that failed.
    /// </returns>
    /// <exception cref="ArgumentNullException">The operations are null.</exception>
    /// <exception cref="CoordinationException">
    /// The request failed, or Consul refused a write after each check passed: <c>access-denied</c> when the token may
    /// not read the write's key, and, for a write other than a lock, <c>unavailable</c> otherwise, each with nothing
    /// written.
    /// </exception>
    public async ValueTask<int> TransactAsync(
        IReadOnlyList<ConsulTxnKv> operations,
        CancellationToken cancellationToken
    )
    {
        var (failed, _) = await SendAsync(operations, cancellationToken).ConfigureAwait(false);

        return failed;
    }

    /// <summary>
    /// Sends a transaction that writes keys with a deadline in one keyspace, as <see cref="TransactAsync"/> does, and
    /// marks the keyspace registered with the expiry index when Consul applied it, so later transactions leave its
    /// registration out.
    /// </summary>
    /// <param name="operations">
    /// The operations: the checks first, then the writes, with each key's expiry entry and the keyspace's registration.
    /// </param>
    /// <param name="keyspacePath">The path of the keyspace of the keys.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>
    /// -1 when Consul applied the transaction, -2 when it refused a lock after each check passed, or else the position
    /// of the first check that failed.
    /// </returns>
    /// <exception cref="ArgumentNullException">The operations or the keyspace's path are null.</exception>
    /// <exception cref="CoordinationException">
    /// The request failed, or Consul refused a write after each check passed.
    /// </exception>
    public async ValueTask<int> TransactExpiringAsync(
        List<ConsulTxnKv> operations,
        string keyspacePath,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(keyspacePath);

        var (failed, _) = await TransactWritingAsync(operations, keyspacePath, cancellationToken)
            .ConfigureAwait(false);

        return failed;
    }

    /// <summary>
    /// Sends a transaction as <see cref="TransactAsync"/> does, and returns the index that Consul gave its writes. The
    /// keyspace is marked registered with the expiry index only for a non-null path, so a transaction of persistent
    /// writes adds no registration.
    /// </summary>
    /// <param name="operations">
    /// The operations: the checks first, then the writes, with each key's expiry entry and the keyspace's registration
    /// when the keys carry a deadline.
    /// </param>
    /// <param name="keyspacePath">The path of the keyspace of the keys, or null when none carries a deadline.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>
    /// The position of the first check that failed, -1 when Consul applied the transaction or -2 when it refused a
    /// lock after each check passed; and the highest <c>ModifyIndex</c> of the results of an applied transaction,
    /// which is 0 when the answer names none or when the transaction wasn't applied.
    /// </returns>
    /// <exception cref="ArgumentNullException">The operations are null.</exception>
    /// <exception cref="CoordinationException">
    /// The request failed, or Consul refused a write after each check passed.
    /// </exception>
    public async ValueTask<(int Failed, ulong Index)> TransactWritingAsync(
        IReadOnlyList<ConsulTxnKv> operations,
        string? keyspacePath,
        CancellationToken cancellationToken
    )
    {
        var (failed, results) = await SendMarkingAsync(operations, keyspacePath, cancellationToken)
            .ConfigureAwait(false);
        var index = HighestIndexOf(results);

        return (failed, index);
    }

    /// <summary>
    /// Sends a transaction that creates a key, such as a grant's, as <see cref="TransactWritingAsync"/> does, and
    /// returns the index at which Consul created the key, which the transaction's results give for it.
    /// </summary>
    /// <param name="operations">
    /// The operations: the checks first, then the writes, the last write of the key among them, with the key's expiry
    /// entry and the keyspace's registration when it carries a deadline.
    /// </param>
    /// <param name="path">The path of the key that the transaction creates.</param>
    /// <param name="keyspacePath">The path of the keyspace of the key, or null when it carries no deadline.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>
    /// The position of the first check that failed, -1 when Consul applied the transaction or -2 when it refused a
    /// lock after each check passed; and the <c>CreateIndex</c> of the last result for the key's path, which is 0 when
    /// the answer names none or when the transaction wasn't applied.
    /// </returns>
    /// <exception cref="ArgumentNullException">The operations or the path are null.</exception>
    /// <exception cref="CoordinationException">
    /// The request failed, or Consul refused a write after each check passed.
    /// </exception>
    public async ValueTask<(int Failed, ulong CreateIndex)> TransactCreatingAsync(
        IReadOnlyList<ConsulTxnKv> operations,
        string path,
        string? keyspacePath,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(path);

        var (failed, results) = await SendMarkingAsync(operations, keyspacePath, cancellationToken)
            .ConfigureAwait(false);
        var index = CreateIndexOf(results, path);

        return (failed, index);
    }

    /// <summary>
    /// Reads one key consistently.
    /// </summary>
    /// <param name="path">The key's path.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The key, or null when it is absent.</returns>
    /// <exception cref="ArgumentNullException">The path is null.</exception>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public async ValueTask<ConsulKvEntry?> ReadKeyAsync(
        string path,
        CancellationToken cancellationToken
    )
    {
        var read = new ConsulRead { Consistent = true };
        var found = await Server.ReadAsync(path, read, cancellationToken).ConfigureAwait(false);

        return found.Entries.IsEmpty ? null : found.Entries[0];
    }

    /// <summary>
    /// Reads one key consistently, and leaves it out when it is past its deadline.
    /// </summary>
    /// <param name="path">The key's path.</param>
    /// <param name="now">The instant that the attempt read, as Unix milliseconds.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The key, or null when it is absent or past its deadline.</returns>
    /// <exception cref="ArgumentNullException">The path is null.</exception>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public async ValueTask<ConsulKvEntry?> ReadLiveAsync(
        string path,
        long now,
        CancellationToken cancellationToken
    )
    {
        var stored = await ReadKeyAsync(path, cancellationToken).ConfigureAwait(false);

        return LiveOf(stored, now);
    }

    /// <summary>
    /// Returns a key that a read found when it isn't past its deadline.
    /// </summary>
    /// <param name="stored">The key as a read found it, or null when it is absent.</param>
    /// <param name="now">The instant to compare with the key's deadline, as Unix milliseconds.</param>
    /// <returns>The key, or null when it is absent or past its deadline.</returns>
    public static ConsulKvEntry? LiveOf(ConsulKvEntry? stored, long now) =>
        stored is null || ConsulDeadline.IsPast(stored.Flags, now) ? null : stored;

    /// <summary>
    /// Creates a key with a deadline unless a key before its deadline holds its path: one transaction creates the key
    /// only when it is absent; when the key exists, a consistent read decides, and a key past its deadline is replaced
    /// in a transaction that deletes it by the index read. A key that another writer changed or deleted between the
    /// two repeats the attempt.
    /// </summary>
    /// <param name="write">The write of the key, with its value and its time to live.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>True when the key was created, and false when a key before its deadline holds the path.</returns>
    /// <exception cref="ArgumentNullException">The write is null.</exception>
    /// <exception cref="CoordinationException">
    /// A request failed, Consul refused the write, or every attempt met a change by another writer.
    /// </exception>
    public async ValueTask<bool> CreateExpiringAsync(
        ConsulExpiringWrite write,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(write);

        return await Conflicts
            .RunAsync(token => CreateExpiringOnceAsync(write, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Makes one attempt to create a key with a deadline.
    /// </summary>
    /// <param name="write">The write of the key.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the attempt decided, and whether it created the key.</returns>
    /// <exception cref="CoordinationException">A request failed, or Consul refused the write.</exception>
    private async ValueTask<(bool Done, bool Result)> CreateExpiringOnceAsync(
        ConsulExpiringWrite write,
        CancellationToken cancellationToken
    )
    {
        var now = ConsulDeadline.Now(Time);
        var absent = ConsulOperations.CheckNotExists(write.Path);
        var created = await WriteExpiringAsync(write, absent, now, cancellationToken)
            .ConfigureAwait(false);
        if (created == Applied)
        {
            return (true, true);
        }

        // The key exists: one before its deadline holds the path, and one past it is replaced.
        var stored = await ReadKeyAsync(write.Path, cancellationToken).ConfigureAwait(false);
        if (stored is null)
        {
            return (false, false);
        }

        if (!ConsulDeadline.IsPast(stored.Flags, now))
        {
            return (true, false);
        }

        var expired = ConsulOperations.DeleteCas(write.Path, stored.ModifyIndex);
        var replaced = await WriteExpiringAsync(write, expired, now, cancellationToken)
            .ConfigureAwait(false);

        return (replaced == Applied, true);
    }

    /// <summary>
    /// Writes a key with its deadline and its expiry entry, in a transaction that one check guards.
    /// </summary>
    /// <param name="write">The write of the key.</param>
    /// <param name="check">The check that guards the write.</param>
    /// <param name="now">The instant that the attempt read, as Unix milliseconds.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>-1 when the write was applied, or else 0, the position of the check.</returns>
    /// <exception cref="CoordinationException">The request failed, or Consul refused the write.</exception>
    private async ValueTask<int> WriteExpiringAsync(
        ConsulExpiringWrite write,
        ConsulTxnKv check,
        long now,
        CancellationToken cancellationToken
    )
    {
        var deadline = ConsulDeadline.From(now, write.TimeToLive);
        var set = ConsulOperations.Set(write.Path, write.Value, deadline);
        List<ConsulTxnKv> operations = [check, set];
        var expiring = write.At(deadline);
        Expiry.AddEntries(operations, expiring);

        return await TransactExpiringAsync(operations, write.KeyspacePath, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Sends a transaction as <see cref="SendAsync"/> does, and marks the keyspace registered with the expiry index
    /// when Consul applied it and the path isn't null.
    /// </summary>
    /// <param name="operations">The operations: the checks first, then the writes.</param>
    /// <param name="keyspacePath">The path of the keyspace of the keys, or null when none carries a deadline.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>What <see cref="SendAsync"/> returns.</returns>
    /// <exception cref="ArgumentNullException">The operations are null.</exception>
    /// <exception cref="CoordinationException">
    /// The request failed, or Consul refused a write after each check passed.
    /// </exception>
    private async ValueTask<(int Failed, ImmutableArray<ConsulKvEntry> Results)> SendMarkingAsync(
        IReadOnlyList<ConsulTxnKv> operations,
        string? keyspacePath,
        CancellationToken cancellationToken
    )
    {
        var sent = await SendAsync(operations, cancellationToken).ConfigureAwait(false);
        if (sent.Failed == Applied && keyspacePath is not null)
        {
            Expiry.MarkRegistered(keyspacePath);
        }

        return sent;
    }

    /// <summary>
    /// Sends a transaction whose first operations are its checks, and finds which check failed when Consul rolled it
    /// back.
    /// </summary>
    /// <param name="operations">The operations: the checks first, then the writes.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>
    /// <see cref="Applied"/> and the results when Consul applied the transaction; <see cref="LockRefused"/> and none
    /// when it refused a lock after each check passed; or else the position of the first check that failed and none.
    /// </returns>
    /// <exception cref="ArgumentNullException">The operations are null.</exception>
    /// <exception cref="CoordinationException">
    /// The request failed, or Consul refused a write after each check passed.
    /// </exception>
    private async ValueTask<(int Failed, ImmutableArray<ConsulKvEntry> Results)> SendAsync(
        IReadOnlyList<ConsulTxnKv> operations,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(operations);

        var checks = ChecksOf(operations);
        var outcome = await Server
            .TransactAsync(operations, cancellationToken)
            .ConfigureAwait(false);
        if (outcome.Applied)
        {
            return (Applied, outcome.Results);
        }

        var failed = outcome.FirstFailedIndex();
        if (failed >= 0 && failed < checks)
        {
            return (failed, []);
        }

        if (failed >= checks && failed < operations.Count && operations[failed].Key is { } path)
        {
            // Only a write failed, after each check before it passed. A read of its key with the same token fails as
            // access-denied when the token may not touch the key, which is how Consul refuses such a write; otherwise
            // a lock that failed met another session's lock or a lock delay.
            var read = new ConsulRead();
            await Server.ReadAsync(path, read, cancellationToken).ConfigureAwait(false);
            if (operations[failed].Verb == ConsulTxnKv.Verbs.Lock)
            {
                return (LockRefused, []);
            }
        }

        throw new CoordinationException(
            CoordinationErrorCodes.Unavailable,
            outcomeUnknown: false,
            RefusedMessage
        );
    }

    /// <summary>
    /// Counts the checks at the start of a transaction's operations: each operation before the first that isn't a
    /// <c>check-session</c>, a <c>check-not-exists</c>, a <c>check-index</c> or a <c>delete-cas</c>.
    /// </summary>
    /// <param name="operations">The operations.</param>
    /// <returns>The number of checks.</returns>
    private static int ChecksOf(IReadOnlyList<ConsulTxnKv> operations)
    {
        var checks = 0;
        while (checks < operations.Count && IsCheck(operations[checks]))
        {
            checks++;
        }

        return checks;
    }

    /// <summary>
    /// Finds the highest <c>ModifyIndex</c> among the results of a committed transaction.
    /// </summary>
    /// <param name="results">The entries that the operations read or wrote.</param>
    /// <returns>The highest index, or 0 when there are no results.</returns>
    private static ulong HighestIndexOf(ImmutableArray<ConsulKvEntry> results)
    {
        ulong highest = 0;
        foreach (var result in results)
        {
            highest = Math.Max(highest, result.ModifyIndex);
        }

        return highest;
    }

    /// <summary>
    /// Finds the index at which Consul created a key, from the last result of a committed transaction for its path.
    /// </summary>
    /// <param name="results">The entries that the operations read or wrote.</param>
    /// <param name="path">The key's path.</param>
    /// <returns>The <c>CreateIndex</c> of the last result for the path, or 0 when no result names it.</returns>
    private static ulong CreateIndexOf(ImmutableArray<ConsulKvEntry> results, string path)
    {
        ulong index = 0;
        foreach (var result in results)
        {
            if (string.Equals(result.Key, path, StringComparison.Ordinal))
            {
                index = result.CreateIndex;
            }
        }

        return index;
    }

    /// <summary>
    /// Returns whether an operation checks a key as a read found it, or checks that a session holds a key.
    /// </summary>
    /// <param name="operation">The operation.</param>
    /// <returns>
    /// True for a <c>check-session</c>, a <c>check-not-exists</c>, a <c>check-index</c> or a <c>delete-cas</c>.
    /// </returns>
    private static bool IsCheck(ConsulTxnKv operation) =>
        operation.Verb
            is ConsulTxnKv.Verbs.CheckSession
                or ConsulTxnKv.Verbs.CheckNotExists
                or ConsulTxnKv.Verbs.CheckIndex
                or ConsulTxnKv.Verbs.DeleteCas;
}
