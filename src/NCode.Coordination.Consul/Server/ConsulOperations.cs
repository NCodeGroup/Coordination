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
    /// Creates the check that a key is as a read found it: absent, or at the modify index the read found.
    /// </summary>
    /// <param name="path">The key's path.</param>
    /// <param name="stored">The key as the read found it, or null when it was absent.</param>
    /// <returns>A <c>check-not-exists</c> or a <c>check-index</c> operation.</returns>
    public static ConsulTxnKv Unchanged(string path, ConsulKvEntry? stored) =>
        stored is null ? CheckNotExists(path) : CheckIndex(path, stored.ModifyIndex);

    /// <summary>
    /// Creates the deletion of a key that holds only while the key is as a read found it, which checks it too.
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
}
