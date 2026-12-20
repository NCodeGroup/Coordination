// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// A condition of a transaction, which compares one field of a key or a range of keys with a value.
/// </summary>
internal sealed class EtcdCompare
{
    /// <summary>
    /// The names of the comparisons a condition makes.
    /// </summary>
    public static class Results
    {
        /// <summary>
        /// The field equals the value.
        /// </summary>
        public const string Equal = "EQUAL";

        /// <summary>
        /// The field is greater than the value.
        /// </summary>
        public const string Greater = "GREATER";

        /// <summary>
        /// The field is less than the value.
        /// </summary>
        public const string Less = "LESS";

        /// <summary>
        /// The field does not equal the value.
        /// </summary>
        public const string NotEqual = "NOT_EQUAL";
    }

    /// <summary>
    /// The names of the fields a condition compares.
    /// </summary>
    public static class Targets
    {
        /// <summary>
        /// The key's version.
        /// </summary>
        public const string Version = "VERSION";

        /// <summary>
        /// The key's create revision.
        /// </summary>
        public const string Create = "CREATE";

        /// <summary>
        /// The key's modify revision.
        /// </summary>
        public const string Mod = "MOD";

        /// <summary>
        /// The key's value.
        /// </summary>
        public const string Value = "VALUE";

        /// <summary>
        /// The key's lease ID.
        /// </summary>
        public const string Lease = "LEASE";
    }

    /// <summary>
    /// Gets the comparison to make, one of <see cref="Results"/>.
    /// </summary>
    [JsonPropertyName("result")]
    public string? Result { get; init; }

    /// <summary>
    /// Gets the field to compare, one of <see cref="Targets"/>.
    /// </summary>
    [JsonPropertyName("target")]
    public string? Target { get; init; }

    /// <summary>
    /// Gets the key's bytes.
    /// </summary>
    [JsonPropertyName("key")]
    public byte[]? Key { get; init; }

    /// <summary>
    /// Gets the end of the range of keys to compare, exclusive, or <see langword="null"/> to compare the key alone.
    /// </summary>
    [JsonPropertyName("range_end")]
    public byte[]? RangeEnd { get; init; }

    /// <summary>
    /// Gets the version to compare with when the target is <see cref="Targets.Version"/>.
    /// </summary>
    [JsonPropertyName("version")]
    public long Version { get; init; }

    /// <summary>
    /// Gets the revision to compare with when the target is <see cref="Targets.Create"/>.
    /// </summary>
    [JsonPropertyName("create_revision")]
    public long CreateRevision { get; init; }

    /// <summary>
    /// Gets the revision to compare with when the target is <see cref="Targets.Mod"/>.
    /// </summary>
    [JsonPropertyName("mod_revision")]
    public long ModRevision { get; init; }

    /// <summary>
    /// Gets the value's bytes to compare with when the target is <see cref="Targets.Value"/>.
    /// </summary>
    [JsonPropertyName("value")]
    public byte[]? Value { get; init; }

    /// <summary>
    /// Gets the lease ID to compare with when the target is <see cref="Targets.Lease"/>.
    /// </summary>
    [JsonPropertyName("lease")]
    public long Lease { get; init; }
}
