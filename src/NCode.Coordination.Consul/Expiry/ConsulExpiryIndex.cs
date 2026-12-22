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
    /// <param name="keyspacePath">The keyspace's path, as the key encoding returns it.</param>
    /// <param name="keyPath">The key's path, as the key encoding returns it.</param>
    /// <param name="deadline">The deadline as Unix milliseconds.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">
    /// The keyspace's path is outside the key prefix, or the key's path is outside the keyspace.
    /// </exception>
    public void AddEntries(
        List<ConsulTxnKv> operations,
        string keyspacePath,
        string keyPath,
        ulong deadline
    )
    {
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(keyspacePath);
        ArgumentNullException.ThrowIfNull(keyPath);

        if (!keyspacePath.StartsWith(Keys.Prefix, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "The keyspace's path is outside the key prefix.",
                nameof(keyspacePath)
            );
        }

        if (!keyPath.StartsWith(keyspacePath, StringComparison.Ordinal))
        {
            throw new ArgumentException("The key's path is outside the keyspace.", nameof(keyPath));
        }

        var bucket = ConsulDeadline.BucketOf(deadline);
        var entryPath = ConsulKeys.ForExpiryEntry(keyspacePath, bucket, keyPath);

        var entry = new ConsulTxnKv
        {
            Verb = ConsulTxnKv.Verbs.Set,
            Key = entryPath,
            Value = Encoding.UTF8.GetBytes(keyPath),
        };
        operations.Add(entry);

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
