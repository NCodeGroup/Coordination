// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Consul.Wire;

/// <summary>
/// A key, its value and its indexes, as Consul's key-value store holds them.
/// </summary>
internal sealed class ConsulKvEntry
{
    /// <summary>
    /// Gets the number of times a session has acquired the key's lock.
    /// </summary>
    [JsonPropertyName("LockIndex")]
    public ulong LockIndex { get; init; }

    /// <summary>
    /// Gets the key's path.
    /// </summary>
    [JsonPropertyName("Key")]
    public string? Key { get; init; }

    /// <summary>
    /// Gets the flags the key was written with.
    /// </summary>
    [JsonPropertyName("Flags")]
    public ulong Flags { get; init; }

    /// <summary>
    /// Gets the value's bytes, or <see langword="null"/> when the key holds none.
    /// </summary>
    [JsonPropertyName("Value")]
    public byte[]? Value { get; init; }

    /// <summary>
    /// Gets the ID of the session that holds the key's lock, or <see langword="null"/> when none does.
    /// </summary>
    [JsonPropertyName("Session")]
    public string? Session { get; init; }

    /// <summary>
    /// Gets the index at which the key was created.
    /// </summary>
    [JsonPropertyName("CreateIndex")]
    public ulong CreateIndex { get; init; }

    /// <summary>
    /// Gets the index at which the key was last modified.
    /// </summary>
    [JsonPropertyName("ModifyIndex")]
    public ulong ModifyIndex { get; init; }
}
