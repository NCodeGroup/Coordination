// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Sessions;

/// <summary>
/// The sessions of the Consul provider: each session is a Consul session with a time to live, no health check and the
/// delete behavior, which locks a marker key in its keyspace, and everything bound to the session is a key that it
/// locks, which Consul deletes when the session ends.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <exception cref="ArgumentNullException">The store is null.</exception>
// ADR-1013 rule 1, ADR-1040 rule 1 and ADR-1042 rules 1 and 2.
internal sealed class ConsulSessionService(ConsulStore store) : ISessionService
{
    /// <summary>
    /// The name of every session that the provider opens.
    /// </summary>
    public const string SessionName = "ncode-coordination";

    /// <summary>
    /// The message of the failure when Consul creates a session whose ID isn't one Consul writes.
    /// </summary>
    public const string ForeignIdMessage =
        "Consul created a session whose ID isn't a GUID as Consul writes one, so the session was not opened.";

    /// <summary>
    /// The message of the failure when Consul refuses the lock of a new session's marker key.
    /// </summary>
    public const string MarkerRefusedMessage =
        "Consul refused the lock of the new session's marker key, so the session was not opened.";

    /// <summary>
    /// The message of the failure when Consul renews a session and names no time to live that the provider reads.
    /// </summary>
    public const string NoTimeToLiveMessage =
        "Consul renewed the session but named no time to live that the provider reads.";

    /// <summary>
    /// Gets what the services of the primitives share.
    /// </summary>
    private ConsulStore Store { get; } = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>
    /// Gets the seam that sends the requests to Consul.
    /// </summary>
    private ConsulServer Server => Store.Server;

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    private ConsulKeys Keys => Store.Keys;

    /// <inheritdoc />
    /// <remarks>
    /// The operation creates a Consul session of the time to live rounded up to whole seconds and to at least 10, with
    /// the delete behavior, no health check and the lock delay of the <c>consul.lock-delay</c> extension, none by
    /// default; then one transaction locks the session's marker key. When that transaction fails or Consul refuses the
    /// lock, it destroys the session before it throws.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// The <c>consul.lock-delay</c> extension isn't a whole number of milliseconds or seconds from 0 to 60 seconds.
    /// </exception>
    public async ValueTask<SessionGrant> OpenAsync(
        Keyspace keyspace,
        TimeToLive timeToLive,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(keyspace);
        ArgumentNullException.ThrowIfNull(timeToLive);
        var lockDelay = ConsulCall.LockDelayOf(options, cancellationToken);

        var seconds = ConsulSessionTerm.ToSeconds(timeToLive.Duration);
        var create = new ConsulSessionCreateRequest
        {
            Name = SessionName,
            Ttl = ConsulSessionTerm.Format(seconds),
            Behavior = ConsulSessionCreateRequest.DeleteBehavior,
            LockDelay = lockDelay,
            NodeChecks = [],
        };
        var id = await Server.CreateSessionAsync(create, cancellationToken).ConfigureAwait(false);
        if (!ConsulSessionIds.IsId(id))
        {
            // An ID that isn't a GUID could change the path of the request that destroys it, so the session is left to
            // its time to live.
            throw new CoordinationException(
                CoordinationErrorCodes.Unavailable,
                outcomeUnknown: false,
                ForeignIdMessage
            );
        }

        int failed;
        try
        {
            failed = await LockMarkerAsync(keyspace, id, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await DestroyAfterFailureAsync(id, CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        if (failed != ConsulStore.Applied)
        {
            await DestroyAfterFailureAsync(id, CancellationToken.None).ConfigureAwait(false);
            throw new CoordinationException(
                CoordinationErrorCodes.Unavailable,
                outcomeUnknown: false,
                MarkerRefusedMessage
            );
        }

        var session = new SessionId(keyspace, id);
        var duration = TimeSpan.FromSeconds(seconds);
        var granted = new TimeToLive(duration);

        return new SessionGrant(session, granted);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one renewal of the Consul session, which answers the session's time to live. A session id
    /// that the provider never issued is ended.
    /// </remarks>
    /// <exception cref="CoordinationException">
    /// Consul renewed the session but named no time to live that the provider reads: <c>unavailable</c>, with the
    /// outcome unknown, since the renewal was applied.
    /// </exception>
    public async ValueTask<KeepAliveResult> KeepAliveAsync(
        SessionId session,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(session);
        ConsulCall.Check(options, cancellationToken);

        if (!ConsulSessionIds.TryParse(session, session.Keyspace, out var id))
        {
            return KeepAliveResult.Ended;
        }

        var renewed = await Server.RenewSessionAsync(id, cancellationToken).ConfigureAwait(false);
        if (renewed is null)
        {
            return KeepAliveResult.Ended;
        }

        if (!ConsulSessionTerm.TryParse(renewed.Ttl, out var timeToLive))
        {
            throw new CoordinationException(
                CoordinationErrorCodes.Unavailable,
                outcomeUnknown: true,
                NoTimeToLiveMessage
            );
        }

        return KeepAliveResult.Renewed(timeToLive);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one destruction of the Consul session, which deletes every key bound to the session, its
    /// marker included. Consul destroys a session that has ended already without a failure, and a session id that the
    /// provider never issued sends nothing.
    /// </remarks>
    public async ValueTask CloseAsync(
        SessionId session,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(session);
        ConsulCall.Check(options, cancellationToken);

        if (!ConsulSessionIds.TryParse(session, session.Keyspace, out var id))
        {
            return;
        }

        await Server.DestroySessionAsync(id, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The wait reads the Consul session, then reads it again in blocking reads from each answer's index until Consul
    /// answers that it is gone. A session id that the provider never issued has ended.
    /// </remarks>
    public async ValueTask WaitForEndAsync(
        SessionId session,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(session);
        ConsulCall.Check(options, cancellationToken);

        if (!ConsulSessionIds.TryParse(session, session.Keyspace, out var id))
        {
            return;
        }

        ulong? waitIndex = null;
        while (true)
        {
            var read = await Server
                .ReadSessionAsync(id, waitIndex, cancellationToken)
                .ConfigureAwait(false);
            if (read.Session is null)
            {
                return;
            }

            waitIndex = read.Index;
        }
    }

    /// <summary>
    /// Locks a new session's marker key, in a transaction of that one lock.
    /// </summary>
    /// <param name="keyspace">The keyspace of the session.</param>
    /// <param name="id">The session's ID in Consul.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>-1 when Consul locked the marker, and -2 when it refused the lock.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    private async ValueTask<int> LockMarkerAsync(
        Keyspace keyspace,
        string id,
        CancellationToken cancellationToken
    )
    {
        var marker = Keys.ForSession(keyspace, id);
        var value = ConsulStates.WriteMarker();
        var set = ConsulOperations.Set(marker, value, 0);
        var locked = ConsulOperations.Lock(set, id);
        ConsulTxnKv[] operations = [locked];

        return await Store.TransactAsync(operations, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Destroys a session that failed to open, so it never outlives the failure. A destruction that fails leaves the
    /// session to end with its time to live.
    /// </summary>
    /// <param name="id">The session's ID in Consul.</param>
    /// <param name="cancellationToken">
    /// The token that cancels the destruction, which the callers pass as none, so a canceled opening still destroys its
    /// session.
    /// </param>
    /// <returns>A task that completes when the destruction was tried.</returns>
    private async ValueTask DestroyAfterFailureAsync(string id, CancellationToken cancellationToken)
    {
        try
        {
            await Server.DestroySessionAsync(id, cancellationToken).ConfigureAwait(false);
        }
        catch (CoordinationException)
        {
            // The failure that ended the opening is the one to report; Consul ends the session when its time to live
            // passes.
        }
    }
}
