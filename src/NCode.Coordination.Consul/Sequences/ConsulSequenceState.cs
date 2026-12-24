// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Sequences;

/// <summary>
/// What one attempt knows of a sequence that a group writes.
/// </summary>
/// <param name="key">The key of the sequence.</param>
/// <param name="path">The path of the sequence's key.</param>
internal sealed class ConsulSequenceState(CoordinationKey key, string path)
{
    public CoordinationKey Key { get; } = key;

    public string Path { get; } = path;

    public ConsulKvEntry? Stored { get; set; }

    public long Last { get; set; }

    public bool Changed { get; set; }
}
