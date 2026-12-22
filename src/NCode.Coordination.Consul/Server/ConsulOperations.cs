// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Server;

/// <summary>
/// Builds the operations of the transactions that the primitives send: the checks that guard their outcomes and the
/// writes that follow them.
/// </summary>
// ADR-1040 rule 2.
internal static class ConsulOperations
{
    /// <summary>
    /// Creates the check that a key is absent.
    /// </summary>
    /// <param name="path">The key's path.</param>
    /// <returns>A <c>check-not-exists</c> operation.</returns>
    public static ConsulTxnKv CheckNotExists(string path) =>
        new() { Verb = ConsulTxnKv.Verbs.CheckNotExists, Key = path };

    /// <summary>
    /// Creates the check that a key is as a read found it.
    /// </summary>
    /// <param name="path">The key's path.</param>
    /// <param name="index">The modify index that the read found.</param>
    /// <returns>A <c>check-index</c> operation.</returns>
    public static ConsulTxnKv CheckIndex(string path, ulong index) =>
        new()
        {
            Verb = ConsulTxnKv.Verbs.CheckIndex,
            Key = path,
            Index = index,
        };

    /// <summary>
    /// Creates the check that a session holds a key's lock, such as its marker's, which fails once the session has
    /// ended, since Consul then deletes the key.
    /// </summary>
    /// <param name="path">The key's path.</param>
    /// <param name="session">The session's ID in Consul.</param>
    /// <returns>A <c>check-session</c> operation.</returns>
    public static ConsulTxnKv CheckSession(string path, string session) =>
        new()
        {
            Verb = ConsulTxnKv.Verbs.CheckSession,
            Key = path,
            Session = session,
        };

    /// <summary>
    /// Creates the check that a key is as a read found it: absent, or at the modify index the read found.
    /// </summary>
    /// <param name="path">The key's path.</param>
    /// <param name="stored">The key as the read found it, or null when it was absent.</param>
    /// <returns>A <c>check-not-exists</c> or a <c>check-index</c> operation.</returns>
    public static ConsulTxnKv Unchanged(string path, ConsulKvEntry? stored) =>
        stored is null ? CheckNotExists(path) : CheckIndex(path, stored.ModifyIndex);

    /// <summary>
    /// Creates the deletion of a key that holds only while the key, when it exists, is as a read found it. A key that
    /// is already gone passes, so a delete that needs the key present follows a <c>check-index</c> of it.
    /// </summary>
    /// <param name="path">The key's path.</param>
    /// <param name="index">The modify index that the read found.</param>
    /// <returns>A <c>delete-cas</c> operation.</returns>
    public static ConsulTxnKv DeleteCas(string path, ulong index) =>
        new()
        {
            Verb = ConsulTxnKv.Verbs.DeleteCas,
            Key = path,
            Index = index,
        };

    /// <summary>
    /// Creates the check that guards the write of a key that a read found: the key is as the read found it.
    /// </summary>
    /// <param name="path">The key's path.</param>
    /// <param name="stored">The key as the read found it.</param>
    /// <param name="live">Whether the key was before its deadline when the read found it.</param>
    /// <returns>
    /// A <c>check-index</c> for a key before its deadline, and a <c>delete-cas</c> for one past it, which the write
    /// then replaces, or creates when the key is already gone, since a <c>delete-cas</c> passes for such a key.
    /// </returns>
    public static ConsulTxnKv Guard(string path, ConsulKvEntry stored, bool live) =>
        live ? CheckIndex(path, stored.ModifyIndex) : DeleteCas(path, stored.ModifyIndex);

    /// <summary>
    /// Creates the write of a key's value and flags.
    /// </summary>
    /// <param name="path">The key's path.</param>
    /// <param name="value">The value.</param>
    /// <param name="flags">The flags, which hold the key's deadline, or 0 for a key that has none.</param>
    /// <returns>A <c>set</c> operation.</returns>
    public static ConsulTxnKv Set(string path, byte[] value, ulong flags) =>
        new()
        {
            Verb = ConsulTxnKv.Verbs.Set,
            Key = path,
            Value = value,
            Flags = flags,
        };

    /// <summary>
    /// Creates the write of a key that a session locks, which binds the key to the session, so Consul deletes it when
    /// the session ends.
    /// </summary>
    /// <param name="write">The <c>set</c> of the key's value and flags.</param>
    /// <param name="session">The session's ID in Consul.</param>
    /// <returns>A <c>lock</c> operation that writes what the <c>set</c> writes.</returns>
    /// <exception cref="ArgumentNullException">The write or the session is null.</exception>
    public static ConsulTxnKv Lock(ConsulTxnKv write, string session) =>
        WithSession(write, ConsulTxnKv.Verbs.Lock, session);

    /// <summary>
    /// Creates the write of a key that a session holds, which releases the session's lock, so the key no longer ends
    /// with the session. A write without it would keep the lock.
    /// </summary>
    /// <param name="write">The <c>set</c> of the key's value and flags.</param>
    /// <param name="session">The ID in Consul of the session that holds the key.</param>
    /// <returns>An <c>unlock</c> operation that writes what the <c>set</c> writes.</returns>
    /// <exception cref="ArgumentNullException">The write or the session is null.</exception>
    public static ConsulTxnKv Unlock(ConsulTxnKv write, string session) =>
        WithSession(write, ConsulTxnKv.Verbs.Unlock, session);

    /// <summary>
    /// Creates the deletion of a key.
    /// </summary>
    /// <param name="path">The key's path.</param>
    /// <returns>A <c>delete</c> operation.</returns>
    public static ConsulTxnKv Delete(string path) =>
        new() { Verb = ConsulTxnKv.Verbs.Delete, Key = path };

    /// <summary>
    /// Creates the deletion of every key under a prefix.
    /// </summary>
    /// <param name="prefix">The prefix.</param>
    /// <returns>A <c>delete-tree</c> operation.</returns>
    public static ConsulTxnKv DeleteTree(string prefix) =>
        new() { Verb = ConsulTxnKv.Verbs.DeleteTree, Key = prefix };

    /// <summary>
    /// Creates an operation of a session on a key that writes what a <c>set</c> writes.
    /// </summary>
    /// <param name="write">The <c>set</c> of the key's value and flags.</param>
    /// <param name="verb">The verb, <c>lock</c> or <c>unlock</c>.</param>
    /// <param name="session">The session's ID in Consul.</param>
    /// <returns>The operation.</returns>
    /// <exception cref="ArgumentNullException">The write or the session is null.</exception>
    private static ConsulTxnKv WithSession(ConsulTxnKv write, string verb, string session)
    {
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(session);

        return new ConsulTxnKv
        {
            Verb = verb,
            Key = write.Key,
            Value = write.Value,
            Flags = write.Flags,
            Session = session,
        };
    }
}
