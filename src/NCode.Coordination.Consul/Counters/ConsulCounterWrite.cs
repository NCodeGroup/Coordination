// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Counters;

/// <summary>
/// One counter of a batch: its key, as the attempt read it and as the attempt means to write it. It is the working
/// object of one attempt, which fills in what it read and then changes its count, so those members have setters; no
/// other attempt sees it.
/// </summary>
/// <param name="key">The key of the counter.</param>
/// <param name="path">The path of the counter's key.</param>
/// <param name="timeToLive">The time to live of the first increment of the counter in the batch.</param>
/// <exception cref="ArgumentNullException">The key, the path or the time to live is null.</exception>
internal sealed class ConsulCounterWrite(CoordinationKey key, string path, TimeToLive timeToLive)
{
    /// <summary>
    /// Gets the key of the counter.
    /// </summary>
    public CoordinationKey Key { get; } = key ?? throw new ArgumentNullException(nameof(key));

    /// <summary>
    /// Gets the path of the counter's key.
    /// </summary>
    public string Path { get; } = path ?? throw new ArgumentNullException(nameof(path));

    /// <summary>
    /// Gets the time to live that applies when the write creates the counter.
    /// </summary>
    public TimeToLive TimeToLive { get; } =
        timeToLive ?? throw new ArgumentNullException(nameof(timeToLive));

    /// <summary>
    /// Gets or sets the counter's key as the attempt read it, or null when it is absent.
    /// </summary>
    public ConsulKvEntry? Stored { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the key the attempt read was before its deadline, so the write keeps
    /// that deadline; a key past it counts as absent, and the write replaces it.
    /// </summary>
    public bool Live { get; set; }

    /// <summary>
    /// Gets or sets the count of the counter: what the attempt read, then what the attempt means to write.
    /// </summary>
    public long Count { get; set; }
}
