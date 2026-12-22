// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Text;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Expiry;

/// <summary>
/// Adds the entries of the expiry index to each transaction that writes a deadline, and remembers which keyspaces
/// the index has registered, so that the sweep finds them.
/// </summary>
/// <param name="keys">The encoding of the key paths.</param>
// ADR-1041 rule 7.
internal sealed class ConsulExpiryIndex(ConsulKeys keys)
{
    /// <summary>
    /// The message that refuses a keyspace's path outside the key prefix.
    /// </summary>
    private const string OutsidePrefixMessage = "The keyspace's path is outside the key prefix.";

    /// <summary>
    /// Gets the encoding of the key paths.
    /// </summary>
    private ConsulKeys Keys { get; } = keys;

    /// <summary>
    /// Gets the keyspaces whose registration an applied transaction has written, by path. It holds one entry for each
    /// keyspace that a key with a deadline was written in, so it grows with the keyspaces, never with the keys.
    /// </summary>
    private ConcurrentDictionary<string, bool> Registered { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Appends the operations that index a key's deadline: its entry in the bucket of the deadline and, until the
    /// keyspace is marked registered, the keyspace's registration.
    /// </summary>
    /// <param name="operations">The operations of the transaction, to which these are appended.</param>
    /// <param name="key">The key, its keyspace and its deadline.</param>
    /// <exception cref="ArgumentNullException">The operations, or a path of the key, are null.</exception>
    /// <exception cref="ArgumentException">
    /// The keyspace's path is outside the key prefix, or the key's path is outside the keyspace.
    /// </exception>
    public void AddEntries(List<ConsulTxnKv> operations, ConsulExpiringKey key)
    {
        AddEntry(operations, key);
        AddRegistration(operations, key.KeyspacePath);
    }

    /// <summary>
    /// Appends the operation that indexes a key's deadline: its entry in the bucket of the deadline. A transaction that
    /// writes several keys of one keyspace appends an entry for each and the keyspace's registration once.
    /// </summary>
    /// <param name="operations">The operations of the transaction, to which this one is appended.</param>
    /// <param name="key">The key, its keyspace and its deadline.</param>
    /// <exception cref="ArgumentNullException">The operations, or a path of the key, are null.</exception>
    /// <exception cref="ArgumentException">
    /// The keyspace's path is outside the key prefix, or the key's path is outside the keyspace.
    /// </exception>
    public void AddEntry(List<ConsulTxnKv> operations, ConsulExpiringKey key)
    {
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(key.KeyspacePath, nameof(key));
        ArgumentNullException.ThrowIfNull(key.KeyPath, nameof(key));

        if (!key.KeyspacePath.StartsWith(Keys.Prefix, StringComparison.Ordinal))
        {
            throw new ArgumentException(OutsidePrefixMessage, nameof(key));
        }

        if (!key.KeyPath.StartsWith(key.KeyspacePath, StringComparison.Ordinal))
        {
            throw new ArgumentException("The key's path is outside the keyspace.", nameof(key));
        }

        var bucket = ConsulDeadline.BucketOf(key.Deadline);
        var entryPath = ConsulKeys.ForExpiryEntry(key.KeyspacePath, bucket, key.KeyPath);

        var entry = new ConsulTxnKv
        {
            Verb = ConsulTxnKv.Verbs.Set,
            Key = entryPath,
            Value = Encoding.UTF8.GetBytes(key.KeyPath),
        };
        operations.Add(entry);
    }

    /// <summary>
    /// Appends the operation that registers a keyspace, so that the sweep finds it, unless the keyspace is marked
    /// registered.
    /// </summary>
    /// <param name="operations">The operations of the transaction, to which this one is appended.</param>
    /// <param name="keyspacePath">The keyspace's path, as the key encoding returns it.</param>
    /// <exception cref="ArgumentNullException">The operations or the keyspace's path are null.</exception>
    /// <exception cref="ArgumentException">The keyspace's path is outside the key prefix.</exception>
    public void AddRegistration(List<ConsulTxnKv> operations, string keyspacePath)
    {
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(keyspacePath);

        if (!keyspacePath.StartsWith(Keys.Prefix, StringComparison.Ordinal))
        {
            throw new ArgumentException(OutsidePrefixMessage, nameof(keyspacePath));
        }

        if (Registered.ContainsKey(keyspacePath))
        {
            return;
        }

        var registrationPath = Keys.ForRegistration(keyspacePath);

        var registration = new ConsulTxnKv
        {
            Verb = ConsulTxnKv.Verbs.Set,
            Key = registrationPath,
            Value = Encoding.UTF8.GetBytes(keyspacePath),
        };
        operations.Add(registration);
    }

    /// <summary>
    /// Records that a transaction has applied a keyspace's registration, so that later transactions leave it out.
    /// </summary>
    /// <param name="keyspacePath">The keyspace's path.</param>
    /// <exception cref="ArgumentNullException">The keyspace's path is null.</exception>
    public void MarkRegistered(string keyspacePath)
    {
        ArgumentNullException.ThrowIfNull(keyspacePath);

        Registered[keyspacePath] = true;
    }
}
