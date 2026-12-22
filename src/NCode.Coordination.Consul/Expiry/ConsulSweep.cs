// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text;
using System.Text.Unicode;
using Microsoft.Extensions.Logging;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Logging;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Expiry;

/// <summary>
/// One sweep of the expiry index: deletes each key whose deadline has passed, lowering the count of the set whose
/// member it is, and each index entry that no longer matches its key, in every keyspace the index has registered.
/// </summary>
/// <param name="server">The seam that sends the requests to Consul.</param>
/// <param name="keys">The encoding of the key paths.</param>
/// <param name="time">The clock of the deadlines.</param>
/// <param name="logger">The logger that reports the failed pass of a keyspace.</param>
// ADR-1040 rule 9 and ADR-1041 rule 7.
internal sealed class ConsulSweep(
    ConsulServer server,
    ConsulKeys keys,
    TimeProvider time,
    ILogger<ConsulSweep> logger
)
{
    /// <summary>
    /// The operations that the sweep of one entry takes in a transaction, but for a set's count: one on the entry's
    /// key, a check or a delete, and the delete of the entry itself. An entry that deletes a set's member whose
    /// count it lowers takes a check of the member as well, and adds the write of the set's count, unless an earlier
    /// entry of the transaction lowers the same set's count. A transaction takes entries in order while their
    /// operations fit in Consul's 64.
    /// </summary>
    public const int OperationsPerEntry = 2;

    /// <summary>
    /// The entries that a transaction holds when none of them lowers a set's count, which is only the room a batch
    /// starts with: an entry that lowers a set's count leaves room for fewer.
    /// </summary>
    public const int EntriesPerTransaction = ConsulServer.MaxOperations / OperationsPerEntry;

    /// <summary>
    /// The most keys that the sweep of a bucket reads at once; <see cref="EntriesPerTransaction"/> is a multiple of it.
    /// </summary>
    public const int ReadsAtOnce = 8;

    /// <summary>
    /// The milliseconds of a second, which turns the clock's time into the seconds that name a bucket.
    /// </summary>
    private const long MillisecondsPerSecond = 1_000;

    /// <summary>
    /// Gets the seam that sends the requests to Consul.
    /// </summary>
    private ConsulServer Server { get; } =
        server ?? throw new ArgumentNullException(nameof(server));

    /// <summary>
    /// Gets the encoding of the key paths.
    /// </summary>
    private ConsulKeys Keys { get; } = keys ?? throw new ArgumentNullException(nameof(keys));

    /// <summary>
    /// Gets the clock of the deadlines.
    /// </summary>
    private TimeProvider Time { get; } = time ?? throw new ArgumentNullException(nameof(time));

    /// <summary>
    /// Gets the logger that reports the failed pass of a keyspace.
    /// </summary>
    private ILogger<ConsulSweep> Logger { get; } =
        logger ?? throw new ArgumentNullException(nameof(logger));

    /// <summary>
    /// Gets the lock that guards <see cref="CountReads"/>, which the plans of a group of entries share.
    /// </summary>
    private Lock Gate { get; } = new();

    /// <summary>
    /// Gets the read of each set's key that the bucket being swept started, by the key's path, so the expired members
    /// of one set share one read until a transaction is sent. The sweeper runs one sweep at a time, so one bucket uses
    /// it at a time.
    /// </summary>
    private Dictionary<string, Task<ConsulSetCount?>> CountReads { get; } =
        new(StringComparer.Ordinal);

    /// <summary>
    /// Sweeps every keyspace in the registry, and goes on to the next when the pass of one fails.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the sweep.</param>
    /// <returns>A task that completes when every keyspace is swept.</returns>
    /// <exception cref="CoordinationException">The registry could not be read.</exception>
    public async ValueTask SweepAsync(CancellationToken cancellationToken)
    {
        var now = ConsulDeadline.Now(Time);
        var read = new ConsulRead { Recurse = true, Consistent = true };
        var registry = await Server
            .ReadAsync(Keys.ExpiryRegistry, read, cancellationToken)
            .ConfigureAwait(false);

        // The keyspaces are swept one after another, and the buckets of each too, so the load that a sweep
        // puts on Consul stays bounded however many keyspaces and buckets are due.
        foreach (var entry in registry.Entries)
        {
            var keyspacePath = KeyspaceOf(entry);
            if (keyspacePath is null)
            {
                // The expiry index writes every entry of the registry, so an entry that holds no UTF-8 text, names no
                // keyspace of this prefix or doesn't match its own key was written by something else: the sweep skips
                // it on purpose, since it names no keyspace whose keys the sweep may delete.
                continue;
            }

            await SweepKeyspaceQuietlyAsync(keyspacePath, now, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Reads the keyspace's path from an entry of the registry.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <returns>The path, or null when the entry does not register a keyspace of this prefix.</returns>
    private string? KeyspaceOf(ConsulKvEntry entry)
    {
        var text = ValueOf(entry);
        if (text is null)
        {
            return null;
        }

        if (!text.StartsWith(Keys.Prefix, StringComparison.Ordinal) || !text.EndsWith('/'))
        {
            return null;
        }

        var registration = Keys.ForRegistration(text);

        return string.Equals(registration, entry.Key, StringComparison.Ordinal) ? text : null;
    }

    /// <summary>
    /// Decodes the value of an entry as strict UTF-8.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <returns>The text, or null when the entry holds no value or one that is not UTF-8.</returns>
    private static string? ValueOf(ConsulKvEntry entry)
    {
        if (entry.Value is not { } value || !Utf8.IsValid(value))
        {
            return null;
        }

        return Encoding.UTF8.GetString(value);
    }

    /// <summary>
    /// Sweeps one keyspace, and logs the failure of its pass instead of throwing it, unless the sweep is cancelled.
    /// </summary>
    /// <param name="keyspacePath">The keyspace's path.</param>
    /// <param name="now">The current time as Unix milliseconds.</param>
    /// <param name="cancellationToken">The token that cancels the sweep.</param>
    /// <returns>A task that completes when the pass ends.</returns>
    private async ValueTask SweepKeyspaceQuietlyAsync(
        string keyspacePath,
        long now,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await SweepKeyspaceAsync(keyspacePath, now, cancellationToken).ConfigureAwait(false);
        }
        catch (CoordinationException exception) when (!cancellationToken.IsCancellationRequested)
        {
            // The next sweep runs the pass again, and one keyspace's failure must not stop the others.
            Logger.SweepPassFailed(exception);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // As for a CoordinationException above, but logged as unexpected.
            Logger.SweepPassFaulted(exception);
        }
    }

    /// <summary>
    /// Sweeps each bucket of a keyspace that is due.
    /// </summary>
    /// <param name="keyspacePath">The keyspace's path.</param>
    /// <param name="now">The current time as Unix milliseconds.</param>
    /// <param name="cancellationToken">The token that cancels the sweep.</param>
    /// <returns>A task that completes when each due bucket is swept.</returns>
    private async ValueTask SweepKeyspaceAsync(
        string keyspacePath,
        long now,
        CancellationToken cancellationToken
    )
    {
        var start = ConsulKeys.ForExpiryBuckets(keyspacePath);
        var names = await Server.KeysAsync(start, cancellationToken).ConfigureAwait(false);
        var nowSeconds = now / MillisecondsPerSecond;

        // The buckets are swept one after another, as the keyspaces are, to bound the load on Consul.
        foreach (var name in names)
        {
            if (!TryParseBucket(start, name, out var bucket) || bucket > nowSeconds)
            {
                continue;
            }

            await SweepBucketAsync(keyspacePath, bucket, now, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Reads the bucket a name of the keys under the start of the buckets stands for.
    /// </summary>
    /// <param name="start">The start of the buckets.</param>
    /// <param name="name">The name, which Consul cuts at the first "/" after the start.</param>
    /// <param name="bucket">The bucket in seconds, when the name is one.</param>
    /// <returns>True when the name is digits and a "/" after the start.</returns>
    private static bool TryParseBucket(string start, string name, out long bucket)
    {
        bucket = 0;
        var digitsLength = name.Length - start.Length - 1;
        if (
            digitsLength < 1
            || !name.StartsWith(start, StringComparison.Ordinal)
            || !name.EndsWith('/')
        )
        {
            return false;
        }

        var digits = name.AsSpan(start.Length, digitsLength);

        return long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out bucket);
    }

    /// <summary>
    /// Sweeps the entries of one bucket in transactions of up to 64 operations, Consul's limit, reading the keys of up
    /// to <see cref="ReadsAtOnce"/> entries at once and keeping the entries' order.
    /// </summary>
    /// <param name="keyspacePath">The keyspace's path.</param>
    /// <param name="bucket">The bucket in seconds.</param>
    /// <param name="now">The current time as Unix milliseconds.</param>
    /// <param name="cancellationToken">The token that cancels the sweep.</param>
    /// <returns>A task that completes when the bucket is swept.</returns>
    private async ValueTask SweepBucketAsync(
        string keyspacePath,
        long bucket,
        long now,
        CancellationToken cancellationToken
    )
    {
        var start = ConsulKeys.ForExpiryBucket(keyspacePath, bucket);
        var read = new ConsulRead { Recurse = true, Consistent = true };
        var entries = await Server.ReadAsync(start, read, cancellationToken).ConfigureAwait(false);

        ForgetCountReads();
        var batch = new List<ConsulSweepEntry>(EntriesPerTransaction);
        var operations = 0;
        var all = entries.Entries;
        for (var first = 0; first < all.Length; first += ReadsAtOnce)
        {
            var count = Math.Min(ReadsAtOnce, all.Length - first);
            var plans = new Task<ConsulSweepEntry>[count];
            for (var offset = 0; offset < count; offset++)
            {
                var entry = all[first + offset];
                plans[offset] = PlanAsync(keyspacePath, bucket, now, entry, cancellationToken)
                    .AsTask();
            }

            // Every read of the group ends before its first failure, in the entries' order, is thrown. That failure
            // fails the pass of the whole keyspace, not only its entry's: a failed read is the server's failure, not
            // the entry's, and the next sweep runs the pass again.
            var planned = await Task.WhenAll(plans).ConfigureAwait(false);
            foreach (var plan in planned)
            {
                if (plan.Operations.Length == 0)
                {
                    continue;
                }

                var cost = CostIn(batch, plan);
                if (operations + cost > ConsulServer.MaxOperations)
                {
                    await ApplyAsync(batch, cancellationToken).ConfigureAwait(false);
                    batch.Clear();
                    operations = 0;

                    // The transaction may have written the counts of the sets it lowered, so the next group of entries
                    // reads them again.
                    ForgetCountReads();
                    cost = CostIn(batch, plan);
                }

                batch.Add(plan);
                operations += cost;
            }
        }

        if (batch.Count > 0)
        {
            await ApplyAsync(batch, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Works out the operations that sweep one entry of a bucket.
    /// </summary>
    /// <param name="keyspacePath">The keyspace's path.</param>
    /// <param name="bucket">The bucket in seconds.</param>
    /// <param name="now">The current time as Unix milliseconds.</param>
    /// <param name="entry">The entry.</param>
    /// <param name="cancellationToken">The token that cancels the sweep.</param>
    /// <returns>
    /// The entry's operations and the set's count it lowers, or no operation when the entry needs no sweep yet, such as
    /// one that waits for its deadline.
    /// </returns>
    private async ValueTask<ConsulSweepEntry> PlanAsync(
        string keyspacePath,
        long bucket,
        long now,
        ConsulKvEntry entry,
        CancellationToken cancellationToken
    )
    {
        if (entry.Key is not { } entryPath)
        {
            return ConsulSweepEntry.None;
        }

        var deleteEntry = Operation(ConsulTxnKv.Verbs.DeleteCas, entryPath, entry.ModifyIndex);
        var keyPath = KeyPathOf(keyspacePath, bucket, entry);
        if (keyPath is null)
        {
            // The entry names no key of the keyspace, so it is deleted alone.
            return new ConsulSweepEntry([deleteEntry], null);
        }

        var read = new ConsulRead { Consistent = true };
        var stored = await Server.ReadAsync(keyPath, read, cancellationToken).ConfigureAwait(false);
        if (stored.Entries.Length == 0)
        {
            var checkAbsent = Operation(ConsulTxnKv.Verbs.CheckNotExists, keyPath, 0);
            return new ConsulSweepEntry([checkAbsent, deleteEntry], null);
        }

        var key = stored.Entries[0];
        var inBucket = key.Flags != 0 && ConsulDeadline.BucketOf(key.Flags) == bucket;
        if (!inBucket)
        {
            var checkKey = Operation(ConsulTxnKv.Verbs.CheckIndex, keyPath, key.ModifyIndex);
            return new ConsulSweepEntry([checkKey, deleteEntry], null);
        }

        if (!ConsulDeadline.IsPast(key.Flags, now))
        {
            return ConsulSweepEntry.None;
        }

        var setPath = ConsulKeys.SetOfMember(keyspacePath, keyPath);
        var count = setPath is null
            ? null
            : await ReadCountOnceAsync(setPath, cancellationToken).ConfigureAwait(false);
        if (count is null)
        {
            var deleteKey = Operation(ConsulTxnKv.Verbs.DeleteCas, keyPath, key.ModifyIndex);

            return new ConsulSweepEntry([deleteKey, deleteEntry], null);
        }

        // A delete-cas of a member that another sweep or a remove already deleted applies, and the set's count would
        // then be lowered a second time, so the member's own check comes before its delete.
        var present = Operation(ConsulTxnKv.Verbs.CheckIndex, keyPath, key.ModifyIndex);
        var deleteMember = Operation(ConsulTxnKv.Verbs.Delete, keyPath, 0);

        return new ConsulSweepEntry([present, deleteMember, deleteEntry], count);
    }

    /// <summary>
    /// Forgets every read of a set's key, so the next entry that lowers a set's count reads the key again.
    /// </summary>
    private void ForgetCountReads()
    {
        using var scope = Gate.EnterScope();
        CountReads.Clear();
    }

    /// <summary>
    /// Reads the count of the set whose member the sweep deletes, or shares the read that an earlier entry of the
    /// bucket started.
    /// </summary>
    /// <param name="setPath">The path of the set's key.</param>
    /// <param name="cancellationToken">The token that cancels the sweep.</param>
    /// <returns>The read of the set's key, which every entry of the set awaits.</returns>
    private ValueTask<ConsulSetCount?> ReadCountOnceAsync(
        string setPath,
        CancellationToken cancellationToken
    )
    {
        using var scope = Gate.EnterScope();
        if (!CountReads.TryGetValue(setPath, out var read))
        {
            // The read is kept as a task, since each entry of the set awaits it.
            read = ReadCountAsync(setPath, cancellationToken).AsTask();
            CountReads.Add(setPath, read);
        }

        return new ValueTask<ConsulSetCount?>(read);
    }

    /// <summary>
    /// Reads the count of the set whose member the sweep deletes, and logs a value the provider didn't write.
    /// </summary>
    /// <param name="setPath">The path of the set's key.</param>
    /// <param name="cancellationToken">The token that cancels the sweep.</param>
    /// <returns>
    /// The set's key as the read found it, or null when the set has no key or its key holds a value the provider
    /// didn't write.
    /// </returns>
    /// <exception cref="CoordinationException">The read failed.</exception>
    private async ValueTask<ConsulSetCount?> ReadCountAsync(
        string setPath,
        CancellationToken cancellationToken
    )
    {
        var read = new ConsulRead { Consistent = true };
        var found = await Server.ReadAsync(setPath, read, cancellationToken).ConfigureAwait(false);
        if (found.Entries.IsEmpty)
        {
            return null;
        }

        var stored = found.Entries[0];
        ConsulState state;
        try
        {
            state = ConsulStates.Read(stored.Value);
        }
        catch (CoordinationException exception)
        {
            // Only the read of the value is tried, and it throws only for a value the provider didn't write: the
            // set's members are deleted all the same, without a write of its count, and the pass goes on.
            Logger.SweepCountUnreadable(exception);
            return null;
        }

        return new ConsulSetCount(setPath, stored.ModifyIndex, state);
    }

    /// <summary>
    /// Reads the key's path from an entry of a bucket.
    /// </summary>
    /// <param name="keyspacePath">The keyspace's path.</param>
    /// <param name="bucket">The bucket in seconds.</param>
    /// <param name="entry">The entry.</param>
    /// <returns>The path, or null when the entry names no key of the keyspace.</returns>
    private static string? KeyPathOf(string keyspacePath, long bucket, ConsulKvEntry entry)
    {
        var text = ValueOf(entry);
        if (text is null || !text.StartsWith(keyspacePath, StringComparison.Ordinal))
        {
            return null;
        }

        var expected = ConsulKeys.ForExpiryEntry(keyspacePath, bucket, text);

        return string.Equals(expected, entry.Key, StringComparison.Ordinal) ? text : null;
    }

    /// <summary>
    /// Returns the operations that an entry adds to a batch: its own, and the write of its set's count unless an entry
    /// of the batch already lowers that count.
    /// </summary>
    /// <param name="batch">The entries of the batch.</param>
    /// <param name="entry">The entry to add.</param>
    /// <returns>The number of operations.</returns>
    private static int CostIn(List<ConsulSweepEntry> batch, ConsulSweepEntry entry)
    {
        var cost = entry.Operations.Length;
        if (entry.Count is { } count && !LowersCount(batch, batch.Count, count.Path))
        {
            cost++;
        }

        return cost;
    }

    /// <summary>
    /// Returns whether one of the first entries of a batch lowers a set's count.
    /// </summary>
    /// <param name="batch">The entries of the batch.</param>
    /// <param name="count">The number of entries, from the first, to look at.</param>
    /// <param name="setPath">The path of the set's key.</param>
    /// <returns>True when one of those entries lowers the set's count.</returns>
    private static bool LowersCount(List<ConsulSweepEntry> batch, int count, string setPath)
    {
        for (var position = 0; position < count; position++)
        {
            if (batch[position].Count is { } lowered && lowered.Path == setPath)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Appends a write of the count of each set whose members a batch deletes: the count that the latest read of the
    /// set found, less the members the batch deletes, at that read's index.
    /// </summary>
    /// <param name="operations">The operations of the batch's transaction, to which the writes are appended.</param>
    /// <param name="batch">The entries of the batch.</param>
    private static void AddCountWrites(List<ConsulTxnKv> operations, List<ConsulSweepEntry> batch)
    {
        for (var position = 0; position < batch.Count; position++)
        {
            if (batch[position].Count is not { } first || LowersCount(batch, position, first.Path))
            {
                continue;
            }

            var latest = first;
            var deleted = 0;
            for (var other = position; other < batch.Count; other++)
            {
                if (batch[other].Count is not { } count || count.Path != first.Path)
                {
                    continue;
                }

                deleted++;
                if (count.Index > latest.Index)
                {
                    latest = count;
                }
            }

            var remaining = Math.Max(latest.State.Count - deleted, 0);
            var value = ConsulStates.WithCount(latest.State, remaining);
            var write = new ConsulTxnKv
            {
                Verb = ConsulTxnKv.Verbs.Cas,
                Key = latest.Path,
                Value = value,
                Index = latest.Index,
            };
            operations.Add(write);
        }
    }

    /// <summary>
    /// Sends the operations of a batch in one transaction, with the writes of the sets' counts it lowers, and sends
    /// each entry alone when Consul refuses the transaction, ignoring the refusal of an entry.
    /// </summary>
    /// <param name="batch">The entries of the batch.</param>
    /// <param name="cancellationToken">The token that cancels the sweep.</param>
    /// <returns>A task that completes when the entries are sent.</returns>
    private async ValueTask ApplyAsync(
        List<ConsulSweepEntry> batch,
        CancellationToken cancellationToken
    )
    {
        var operations = new List<ConsulTxnKv>(ConsulServer.MaxOperations);
        foreach (var entry in batch)
        {
            operations.AddRange(entry.Operations);
        }

        AddCountWrites(operations, batch);

        var outcome = await Server
            .TransactAsync(operations, cancellationToken)
            .ConfigureAwait(false);
        if (outcome.Applied || batch.Count == 1)
        {
            return;
        }

        foreach (var entry in batch)
        {
            // A refusal means another instance swept the entry, or its key or its set's count changed, and the next
            // sweep decides again.
            List<ConsulSweepEntry> alone = [entry];
            await ApplyAsync(alone, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Creates an operation of a transaction.
    /// </summary>
    /// <param name="verb">The operation's verb.</param>
    /// <param name="path">The key's path.</param>
    /// <param name="index">The index to compare, or 0 for a verb that has none.</param>
    /// <returns>The operation.</returns>
    private static ConsulTxnKv Operation(string verb, string path, ulong index) =>
        new()
        {
            Verb = verb,
            Key = path,
            Index = index,
        };
}
