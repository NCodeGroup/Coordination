// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Server;

namespace NCode.Coordination.Consul.Watches;

/// <summary>
/// What a loop of blocking reads reads: the path of a key or of a prefix, and how the reads ask Consul to answer. The
/// provider's watches of one target share one loop.
/// </summary>
// ADR-1059 rule 1.
internal readonly record struct ConsulWatchTarget
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ConsulWatchTarget"/> struct.
    /// </summary>
    /// <param name="path">The path of the key or of the prefix.</param>
    /// <param name="read">How the reads ask Consul to answer: for a prefix, every key that starts with it.</param>
    /// <exception cref="ArgumentNullException">The path is null.</exception>
    public ConsulWatchTarget(string path, ConsulRead read)
    {
        Path = path ?? throw new ArgumentNullException(nameof(path));
        Read = read;
    }

    /// <summary>
    /// Gets the path of the key or of the prefix.
    /// </summary>
    public string Path { get; }

    /// <summary>
    /// Gets how the reads ask Consul to answer.
    /// </summary>
    public ConsulRead Read { get; }
}
