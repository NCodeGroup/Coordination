// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text;
using System.Text.Unicode;
using Microsoft.Extensions.Logging;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Logging;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Expiry;

/// <summary>
/// One sweep of the expiry index: deletes each key whose deadline has passed, and each index entry that no longer
/// matches its key, in every keyspace the index has registered.
/// </summary>
/// <param name="server">The seam that sends the requests to Consul.</param>
/// <param name="keys">The encoding of the key paths.</param>
/// <param name="time">The clock of the deadlines.</param>
/// <param name="logger">The logger that reports the failed pass of a keyspace.</param>
// ADR-1041 rule 7.
internal sealed class ConsulSweep(
    ConsulServer server,
    ConsulKeys keys,
    TimeProvider time,
    ILogger<ConsulSweep> logger
)
{
    /// <summary>
    /// The most operations that the sweep of one entry takes in a transaction: one on the entry's key, a check or a
    /// delete, and the delete of the entry itself.
    /// </summary>
    public const int OperationsPerEntry = 2;

    /// <summary>
    /// The most entries whose operations fit in one transaction, at <see cref="OperationsPerEntry"/> operations each.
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
    /// Sweeps the entries of one bucket in transactions of up to <see cref="EntriesPerTransaction"/> entries, reading
    /// the keys of up to <see cref="ReadsAtOnce"/> entries at once and keeping the entries' order.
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

        var batch = new List<ConsulTxnKv[]>(EntriesPerTransaction);
        var all = entries.Entries;
        for (var first = 0; first < all.Length; first += ReadsAtOnce)
        {
            var count = Math.Min(ReadsAtOnce, all.Length - first);
            var plans = new Task<ConsulTxnKv[]>[count];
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
            foreach (var operations in planned)
            {
                if (operations.Length == 0)
                {
                    continue;
                }

                batch.Add(operations);
                if (batch.Count < EntriesPerTransaction)
                {
                    continue;
                }

                await ApplyAsync(batch, cancellationToken).ConfigureAwait(false);
                batch.Clear();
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
    /// The operations, or the shared empty array when the entry needs none, such as one that waits for its deadline.
    /// </returns>
    private async ValueTask<ConsulTxnKv[]> PlanAsync(
        string keyspacePath,
        long bucket,
        long now,
        ConsulKvEntry entry,
        CancellationToken cancellationToken
    )
    {
        if (entry.Key is not { } entryPath)
        {
            return [];
        }

        var deleteEntry = Operation(ConsulTxnKv.Verbs.DeleteCas, entryPath, entry.ModifyIndex);
        var keyPath = KeyPathOf(keyspacePath, bucket, entry);
        if (keyPath is null)
        {
            // The entry names no key of the keyspace, so it is deleted alone.
            return [deleteEntry];
        }

        var read = new ConsulRead { Consistent = true };
        var stored = await Server.ReadAsync(keyPath, read, cancellationToken).ConfigureAwait(false);
        if (stored.Entries.Length == 0)
        {
            var checkAbsent = Operation(ConsulTxnKv.Verbs.CheckNotExists, keyPath, 0);
            return [checkAbsent, deleteEntry];
        }

        var key = stored.Entries[0];
        var inBucket = key.Flags != 0 && ConsulDeadline.BucketOf(key.Flags) == bucket;
        if (!inBucket)
        {
            var checkKey = Operation(ConsulTxnKv.Verbs.CheckIndex, keyPath, key.ModifyIndex);
            return [checkKey, deleteEntry];
        }

        if (!ConsulDeadline.IsPast(key.Flags, now))
        {
            return [];
        }

        var deleteKey = Operation(ConsulTxnKv.Verbs.DeleteCas, keyPath, key.ModifyIndex);
        return [deleteKey, deleteEntry];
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
    /// Sends the operations of up to <see cref="EntriesPerTransaction"/> entries in one transaction, and sends each
    /// entry's operations alone when Consul refuses the transaction, ignoring the refusal of an entry.
    /// </summary>
    /// <param name="batch">The operations of each entry.</param>
    /// <param name="cancellationToken">The token that cancels the sweep.</param>
    /// <returns>A task that completes when the entries are sent.</returns>
    private async ValueTask ApplyAsync(
        List<ConsulTxnKv[]> batch,
        CancellationToken cancellationToken
    )
    {
        var operations = new List<ConsulTxnKv>(batch.Count * OperationsPerEntry);
        foreach (var entry in batch)
        {
            operations.AddRange(entry);
        }

        var outcome = await Server
            .TransactAsync(operations, cancellationToken)
            .ConfigureAwait(false);
        if (outcome.Applied || batch.Count == 1)
        {
            return;
        }

        foreach (var entry in batch)
        {
            // A refusal means another instance swept the entry or its key changed, and the next sweep decides again.
            _ = await Server.TransactAsync(entry, cancellationToken).ConfigureAwait(false);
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
