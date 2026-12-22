// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Occurrences;

/// <summary>
/// The occurrences of the Consul provider: each is one key whose flags hold its deadline, which every read honors.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <exception cref="ArgumentNullException">The store is null.</exception>
// ADR-1015 rule 1, ADR-1040 rules 2 to 4 and ADR-1041 rules 6 and 7.
internal sealed class ConsulOccurrenceService(ConsulStore store) : IOccurrenceService
{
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
    /// The operation is one transaction that creates the key only when it is absent. When the key exists, a consistent
    /// read decides: a key before its deadline is a duplicate, and one past it is replaced in a transaction that holds
    /// only while the key is as the read found it. It fails closed: every failure throws.
    /// </remarks>
    public async ValueTask<OccurrenceStatus> TryRecordAsync(
        CoordinationKey key,
        TimeToLive timeToLive,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(timeToLive);
        ConsulCall.Check(options, cancellationToken);

        var keyspacePath = Keys.ForKeyspace(key.Keyspace);
        var path = Keys.ForKey(key, ConsulKeys.Occurrences);
        var value = ConsulStates.WriteKey(key);
        var write = new ConsulExpiringWrite
        {
            KeyspacePath = keyspacePath,
            Path = path,
            Value = value,
            TimeToLive = timeToLive,
        };

        return await Conflicts
            .RunAsync(token => RecordOnceAsync(write, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Makes one attempt to record an occurrence.
    /// </summary>
    /// <param name="write">The write of the occurrence's key.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the attempt decided, and the status it decided.</returns>
    /// <exception cref="CoordinationException">A request failed.</exception>
    private async ValueTask<(bool Done, OccurrenceStatus Result)> RecordOnceAsync(
        ConsulExpiringWrite write,
        CancellationToken cancellationToken
    )
    {
        var now = ConsulDeadline.Now(Time);
        var absent = ConsulOperations.CheckNotExists(write.Path);
        var created = await WriteAsync(write, absent, now, cancellationToken).ConfigureAwait(false);
        if (created == ConsulStore.Applied)
        {
            return (true, OccurrenceStatus.Recorded);
        }

        // The key exists: one before its deadline is a duplicate, and one past it is replaced.
        var read = new ConsulRead { Consistent = true };
        var found = await Server
            .ReadAsync(write.Path, read, cancellationToken)
            .ConfigureAwait(false);
        if (found.Entries.IsEmpty)
        {
            return (false, OccurrenceStatus.Duplicate);
        }

        var stored = found.Entries[0];
        if (!ConsulDeadline.IsPast(stored.Flags, now))
        {
            return (true, OccurrenceStatus.Duplicate);
        }

        var expired = ConsulOperations.DeleteCas(write.Path, stored.ModifyIndex);
        var replaced = await WriteAsync(write, expired, now, cancellationToken)
            .ConfigureAwait(false);

        return (replaced == ConsulStore.Applied, OccurrenceStatus.Recorded);
    }

    /// <summary>
    /// Writes an occurrence's key with its deadline and its expiry entry, in a transaction that one check guards.
    /// </summary>
    /// <param name="write">The write of the occurrence's key.</param>
    /// <param name="check">The check that guards the write.</param>
    /// <param name="now">The instant that the attempt read, as Unix milliseconds.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>-1 when the write was applied, or else 0, the position of the check.</returns>
    /// <exception cref="CoordinationException">The request failed, or Consul refused the write.</exception>
    private async ValueTask<int> WriteAsync(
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

        var failed = await Store
            .TransactAsync(operations, 1, cancellationToken)
            .ConfigureAwait(false);
        if (failed == ConsulStore.Applied)
        {
            Expiry.MarkRegistered(write.KeyspacePath);
        }

        return failed;
    }
}
