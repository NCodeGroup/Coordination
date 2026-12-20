// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Server;

namespace NCode.Coordination.Etcd.Leases;

/// <summary>
/// Grants, renews and revokes etcd leases, and attaches the keys of a write with a time to live to a pooled lease.
/// </summary>
/// <param name="server">The seam that sends the requests to etcd.</param>
/// <param name="time">The time provider that times each grant and each lease's remaining term.</param>
// ADR-1049 rule 6 and ADR-1050 rules 1 and 2.
internal sealed class EtcdLeases(EtcdServer server, TimeProvider time)
{
    /// <summary>
    /// The message of the failure of a write whose lease ended twice before the write reached it.
    /// </summary>
    public const string LeaseEndedMessage =
        "The etcd lease granted for the write ended before the write reached it, so nothing was written.";

    /// <summary>
    /// Gets the seam that sends the requests to etcd.
    /// </summary>
    private EtcdServer Server { get; } = server;

    /// <summary>
    /// Gets the time provider that times each grant.
    /// </summary>
    private TimeProvider Time { get; } = time;

    /// <summary>
    /// Gets the leases that this instance granted and a later write may reuse.
    /// </summary>
    public EtcdLeasePool Pool { get; } = new(time);

    /// <summary>
    /// Grants a lease.
    /// </summary>
    /// <param name="seconds">The time to live to ask for, in seconds.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The lease that etcd granted, with the timestamp taken before the grant was sent.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public async ValueTask<EtcdGrantedLease> GrantAsync(
        long seconds,
        CancellationToken cancellationToken
    )
    {
        var sentAt = Time.GetTimestamp();
        var response = await Server
            .LeaseGrantAsync(seconds, cancellationToken)
            .ConfigureAwait(false);

        return new EtcdGrantedLease(response.Id, response.Ttl, sentAt);
    }

    /// <summary>
    /// Renews a lease once.
    /// </summary>
    /// <param name="id">The ID of the lease.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The renewed time to live in seconds, or null when the lease is gone.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public async ValueTask<long?> KeepAliveAsync(long id, CancellationToken cancellationToken)
    {
        try
        {
            var response = await Server
                .LeaseKeepAliveAsync(id, cancellationToken)
                .ConfigureAwait(false);

            return response.Ttl > 0 ? response.Ttl : null;
        }
        catch (EtcdLeaseNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Revokes a lease, which deletes the keys attached to it.
    /// </summary>
    /// <param name="id">The ID of the lease.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>True when etcd revoked the lease; false when etcd no longer knows it.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public async ValueTask<bool> RevokeAsync(long id, CancellationToken cancellationToken)
    {
        try
        {
            await Server.LeaseRevokeAsync(id, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (EtcdLeaseNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    /// Reads the time to live of a lease.
    /// </summary>
    /// <param name="id">The ID of the lease.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The time to live in seconds, or null when the lease is gone.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public async ValueTask<long?> TimeToLiveAsync(long id, CancellationToken cancellationToken)
    {
        try
        {
            var response = await Server
                .LeaseTimeToLiveAsync(id, cancellationToken)
                .ConfigureAwait(false);

            return response.Ttl < 0 ? null : response.Ttl;
        }
        catch (EtcdLeaseNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Runs a write that attaches its keys to a lease that lasts at least the time to live.
    /// </summary>
    /// <typeparam name="T">The type that the write returns.</typeparam>
    /// <param name="timeToLive">The time to live of the keys that the write attaches.</param>
    /// <param name="write">The write, which takes the ID of the lease and attaches its keys to it.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>What the write returned.</returns>
    /// <exception cref="ArgumentNullException">The time to live or the write is null.</exception>
    /// <exception cref="CoordinationException">
    /// The request to grant a lease or the write failed, or the lease ended before the write reached it twice.
    /// </exception>
    public async ValueTask<T> AttachAsync<T>(
        TimeToLive timeToLive,
        Func<long, CancellationToken, ValueTask<T>> write,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(timeToLive);
        ArgumentNullException.ThrowIfNull(write);

        var seconds = EtcdLeaseTerm.ToSeconds(timeToLive.Duration);
        Pool.DropEnded();
        if (!Pool.TryFind(seconds, out var lease))
        {
            lease = await GrantForAsync(seconds, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            return await write(lease.Id, cancellationToken).ConfigureAwait(false);
        }
        catch (EtcdLeaseNotFoundException)
        {
            Pool.Drop(lease.Id);
        }

        lease = await GrantForAsync(seconds, cancellationToken).ConfigureAwait(false);

        try
        {
            return await write(lease.Id, cancellationToken).ConfigureAwait(false);
        }
        catch (EtcdLeaseNotFoundException exception)
        {
            Pool.Drop(lease.Id);

            throw new CoordinationException(
                CoordinationErrorCodes.Unavailable,
                false,
                LeaseEndedMessage,
                exception
            );
        }
    }

    /// <summary>
    /// Runs a write that attaches its keys to leases of several times to live, each lasting at least its time to live.
    /// </summary>
    /// <typeparam name="T">The type that the write returns.</typeparam>
    /// <param name="timesToLive">The times to live of the keys that the write attaches, which may repeat.</param>
    /// <param name="write">
    /// The write, which takes the ID of the lease of each time to live, keyed by its whole seconds as
    /// <see cref="EtcdLeaseTerm.ToSeconds"/> rounds it, and attaches each key to the lease of its time to live.
    /// </param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>What the write returned.</returns>
    /// <exception cref="ArgumentNullException">The times to live or the write is null.</exception>
    /// <exception cref="CoordinationException">
    /// A request to grant a lease or the write failed, or a lease ended before the write reached it twice.
    /// </exception>
    public async ValueTask<T> AttachEachAsync<T>(
        IReadOnlyCollection<TimeToLive> timesToLive,
        Func<IReadOnlyDictionary<long, long>, CancellationToken, ValueTask<T>> write,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(timesToLive);
        ArgumentNullException.ThrowIfNull(write);

        var seconds = new SortedSet<long>();
        foreach (var timeToLive in timesToLive)
        {
            ArgumentNullException.ThrowIfNull(timeToLive, nameof(timesToLive));
            var timeToLiveSeconds = EtcdLeaseTerm.ToSeconds(timeToLive.Duration);
            seconds.Add(timeToLiveSeconds);
        }

        Pool.DropEnded();
        var leases = new Dictionary<long, long>(seconds.Count);
        foreach (var term in seconds)
        {
            if (!Pool.TryFind(term, out var lease))
            {
                lease = await GrantForAsync(term, cancellationToken).ConfigureAwait(false);
            }

            leases[term] = lease.Id;
        }

        try
        {
            return await write(leases, cancellationToken).ConfigureAwait(false);
        }
        catch (EtcdLeaseNotFoundException)
        {
            foreach (var id in leases.Values)
            {
                Pool.Drop(id);
            }
        }

        foreach (var term in seconds)
        {
            var lease = await GrantForAsync(term, cancellationToken).ConfigureAwait(false);
            leases[term] = lease.Id;
        }

        try
        {
            return await write(leases, cancellationToken).ConfigureAwait(false);
        }
        catch (EtcdLeaseNotFoundException exception)
        {
            foreach (var id in leases.Values)
            {
                Pool.Drop(id);
            }

            throw new CoordinationException(
                CoordinationErrorCodes.Unavailable,
                false,
                LeaseEndedMessage,
                exception
            );
        }
    }

    /// <summary>
    /// Grants a lease for a write of the seconds, longer by the reuse window, and pools it unless the window is 0.
    /// </summary>
    /// <param name="seconds">The seconds that the write asks for.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The lease that etcd granted.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    private async ValueTask<EtcdGrantedLease> GrantForAsync(
        long seconds,
        CancellationToken cancellationToken
    )
    {
        var window = EtcdLeaseTerm.ReuseWindowSeconds(seconds);
        var lease = await GrantAsync(seconds + window, cancellationToken).ConfigureAwait(false);
        if (window != 0)
        {
            Pool.Add(lease);
        }

        return lease;
    }
}
