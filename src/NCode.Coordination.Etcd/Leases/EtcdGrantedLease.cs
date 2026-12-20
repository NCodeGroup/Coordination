// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Leases;

/// <summary>
/// An etcd lease that the provider granted, with the time its term started to count.
/// </summary>
/// <param name="Id">The lease id that etcd granted.</param>
/// <param name="GrantedSeconds">The seconds that etcd granted.</param>
/// <param name="SentAt">A timestamp of the time provider, taken before the grant was sent.</param>
// ADR-1049 rule 6.
internal sealed record EtcdGrantedLease(long Id, long GrantedSeconds, long SentAt)
{
    /// <summary>
    /// Returns how much of the lease's term is left.
    /// </summary>
    /// <param name="time">The time provider that took <see cref="SentAt"/>.</param>
    /// <returns>
    /// The granted seconds less the time since the grant was sent; zero or less when the lease has ended.
    /// </returns>
    public TimeSpan Remaining(TimeProvider time) =>
        TimeSpan.FromSeconds(GrantedSeconds) - time.GetElapsedTime(SentAt);
}
