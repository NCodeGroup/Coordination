// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics.CodeAnalysis;

namespace NCode.Coordination.Etcd.Leases;

/// <summary>
/// Holds the leases that the provider granted so that a later write may reuse one.
/// </summary>
/// <param name="time">The time provider that measures how much of each lease is left.</param>
// ADR-1049 rule 6.
internal sealed class EtcdLeasePool(TimeProvider time)
{
    private TimeProvider Time { get; } = time;

    private Lock Gate { get; } = new();

    private List<EtcdGrantedLease> Leases { get; } = [];

    /// <summary>
    /// Gets how many leases the pool holds.
    /// </summary>
    public int Count
    {
        get
        {
            lock (Gate)
            {
                return Leases.Count;
            }
        }
    }

    /// <summary>
    /// Drops each lease that has ended, then looks for one that a write for the seconds may reuse.
    /// </summary>
    /// <param name="seconds">The seconds the write asks for.</param>
    /// <param name="lease">The lease with at least the seconds and at most the reuse window more left, when found.</param>
    /// <returns><see langword="true"/> when a lease was found; otherwise <see langword="false"/>.</returns>
    public bool TryFind(long seconds, [NotNullWhen(true)] out EtcdGrantedLease? lease)
    {
        lock (Gate)
        {
            Leases.RemoveAll(x => x.Remaining(Time) <= TimeSpan.Zero);

            var window = EtcdLeaseTerm.ReuseWindowSeconds(seconds);
            if (window == 0)
            {
                lease = null;
                return false;
            }

            var least = TimeSpan.FromSeconds(seconds);
            var most = TimeSpan.FromSeconds(seconds + window);
            foreach (var candidate in Leases)
            {
                var remaining = candidate.Remaining(Time);
                if (remaining < least || remaining > most)
                    continue;

                lease = candidate;
                return true;
            }

            lease = null;
            return false;
        }
    }

    /// <summary>
    /// Adds a granted lease.
    /// </summary>
    /// <param name="lease">The lease to add.</param>
    public void Add(EtcdGrantedLease lease)
    {
        lock (Gate)
        {
            Leases.Add(lease);
        }
    }

    /// <summary>
    /// Drops the lease with an id, when the pool holds it.
    /// </summary>
    /// <param name="id">The lease id.</param>
    public void Drop(long id)
    {
        lock (Gate)
        {
            Leases.RemoveAll(x => x.Id == id);
        }
    }
}
