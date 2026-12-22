// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Consul.Wire;

/// <summary>
/// An operation of a transaction on the key-value store.
/// </summary>
internal sealed class ConsulTxnKv
{
    /// <summary>
    /// The names of the operations a transaction makes on the key-value store, as Consul spells them. The list holds
    /// every verb that Consul takes, though the provider sends only some of them yet: the primitives send the others
    /// once they are built.
    /// </summary>
    public static class Verbs
    {
        /// <summary>
        /// Writes the key.
        /// </summary>
        public const string Set = "set";

        /// <summary>
        /// Writes the key when its modify index equals the index.
        /// </summary>
        public const string Cas = "cas";

        /// <summary>
        /// Acquires the key's lock for the session.
        /// </summary>
        public const string Lock = "lock";

        /// <summary>
        /// Releases the key's lock held by the session.
        /// </summary>
        public const string Unlock = "unlock";

        /// <summary>
        /// Reads the key, failing the transaction when it is absent.
        /// </summary>
        public const string Get = "get";

        /// <summary>
        /// Reads the key, answering an empty result when it is absent.
        /// </summary>
        public const string GetOrEmpty = "get-or-empty";

        /// <summary>
        /// Reads every key under the prefix.
        /// </summary>
        public const string GetTree = "get-tree";

        /// <summary>
        /// Fails the transaction unless the key's modify index equals the index.
        /// </summary>
        public const string CheckIndex = "check-index";

        /// <summary>
        /// Fails the transaction unless the key is locked by the session.
        /// </summary>
        public const string CheckSession = "check-session";

        /// <summary>
        /// Fails the transaction when the key exists.
        /// </summary>
        public const string CheckNotExists = "check-not-exists";

        /// <summary>
        /// Deletes the key.
        /// </summary>
        public const string Delete = "delete";

        /// <summary>
        /// Deletes every key under the prefix.
        /// </summary>
        public const string DeleteTree = "delete-tree";

        /// <summary>
        /// Deletes the key when its modify index equals the index.
        /// </summary>
        public const string DeleteCas = "delete-cas";
    }

    /// <summary>
    /// Gets the operation to make, one of <see cref="Verbs"/>.
    /// </summary>
    [JsonPropertyName("Verb")]
    public string? Verb { get; init; }

    /// <summary>
    /// Gets the key's path, or the prefix of a tree operation.
    /// </summary>
    [JsonPropertyName("Key")]
    public string? Key { get; init; }

    /// <summary>
    /// Gets the value's bytes to write.
    /// </summary>
    [JsonPropertyName("Value")]
    public byte[]? Value { get; init; }

    /// <summary>
    /// Gets the flags to write the key with.
    /// </summary>
    [JsonPropertyName("Flags")]
    public ulong Flags { get; init; }

    /// <summary>
    /// Gets the index to compare with the key's modify index.
    /// </summary>
    [JsonPropertyName("Index")]
    public ulong Index { get; init; }

    /// <summary>
    /// Gets the ID of the session that acquires, releases or is checked against the key's lock.
    /// </summary>
    [JsonPropertyName("Session")]
    public string? Session { get; init; }
}
