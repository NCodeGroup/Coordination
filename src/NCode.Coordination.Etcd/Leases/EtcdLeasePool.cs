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
    /// <summary>
    /// Gets the time provider that measures how much of each lease is left.
    /// </summary>
    private TimeProvider Time { get; } = time;

    /// <summary>
    /// Gets the lock that guards <see cref="Leases"/>.
    /// </summary>
    private Lock Gate { get; } = new();

    /// <summary>
    /// Gets the leases that the pool holds.
    /// </summary>
    private List<EtcdGrantedLease> Leases { get; } = [];

    /// <summary>
    /// Gets how many leases the pool holds.
    /// </summary>
    /// <remarks>
    /// Only tests read it, to see what a call leaves in the pool: that <see cref="DropEnded"/> removes an ended lease,
    /// which <see cref="TryFind"/> can't show, since it passes over an ended lease as over one with too few seconds
    /// left.
    /// </remarks>
    public int Count
    {
        get
        {
            using var scope = Gate.EnterScope();
            return Leases.Count;
        }
    }

    /// <summary>
    /// Drops each lease that has ended.
    /// </summary>
    public void DropEnded()
    {
        using var scope = Gate.EnterScope();
        Leases.RemoveAll(x => x.Remaining(Time) <= TimeSpan.Zero);
    }

    /// <summary>
    /// Looks for a lease that a write for the seconds may reuse.
    /// </summary>
    /// <param name="seconds">The seconds the write asks for.</param>
    /// <param name="lease">
    /// The lease with at least the seconds and at most the reuse window more left, when found.
    /// </param>
    /// <returns><see langword="true"/> when a lease was found; otherwise <see langword="false"/>.</returns>
    public bool TryFind(long seconds, [NotNullWhen(true)] out EtcdGrantedLease? lease)
    {
        var window = EtcdLeaseTerm.ReuseWindowSeconds(seconds);
        if (window == 0)
        {
            lease = null;
            return false;
        }

        var least = TimeSpan.FromSeconds(seconds);
        var most = TimeSpan.FromSeconds(seconds + window);

        using var scope = Gate.EnterScope();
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

    /// <summary>
    /// Adds a granted lease.
    /// </summary>
    /// <param name="lease">The lease to add.</param>
    public void Add(EtcdGrantedLease lease)
    {
        using var scope = Gate.EnterScope();
        Leases.Add(lease);
    }

    /// <summary>
    /// Drops the lease with an id, when the pool holds it.
    /// </summary>
    /// <param name="id">The lease id.</param>
    public void Drop(long id)
    {
        using var scope = Gate.EnterScope();
        Leases.RemoveAll(x => x.Id == id);
    }
}
