// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Counters;

/// <summary>
/// One counter of a batch: its key, as the attempt read it and as the attempt means to write it.
/// </summary>
/// <param name="key">The key of the counter.</param>
/// <param name="name">The etcd key of the counter.</param>
/// <param name="timeToLive">The time to live of the first increment of the counter in the batch.</param>
/// <exception cref="ArgumentNullException">The key, the name or the time to live is null.</exception>
internal sealed class EtcdCounterWrite(CoordinationKey key, byte[] name, TimeToLive timeToLive)
{
    /// <summary>
    /// Gets the key of the counter.
    /// </summary>
    public CoordinationKey Key { get; } = key ?? throw new ArgumentNullException(nameof(key));

    /// <summary>
    /// Gets the etcd key of the counter.
    /// </summary>
    public byte[] Name { get; } = name ?? throw new ArgumentNullException(nameof(name));

    /// <summary>
    /// Gets the time to live that applies when the write creates the counter.
    /// </summary>
    public TimeToLive TimeToLive { get; } =
        timeToLive ?? throw new ArgumentNullException(nameof(timeToLive));

    /// <summary>
    /// Gets the whole seconds of the lease that the counter is attached to when the write creates it.
    /// </summary>
    public long Seconds { get; } = EtcdLeaseTerm.ToSeconds(timeToLive.Duration);

    /// <summary>
    /// Gets or sets the counter as the attempt read it, or null when the counter is absent.
    /// </summary>
    public EtcdKeyValue? Stored { get; set; }

    /// <summary>
    /// Gets or sets the count of the counter: what the attempt read, then what the attempt means to write.
    /// </summary>
    public long Count { get; set; }
}
