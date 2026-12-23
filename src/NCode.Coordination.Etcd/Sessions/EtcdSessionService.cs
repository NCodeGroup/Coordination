// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Logging;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Logging;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Values;
using NCode.Coordination.Etcd.Watches;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Sessions;

/// <summary>
/// The sessions of the etcd provider: each session is an etcd lease that holds a marker key in its keyspace, and
/// everything bound to the session is a key attached to the same lease, which etcd deletes when the lease ends.
/// </summary>
/// <param name="server">The seam to etcd.</param>
/// <param name="leases">The lease layer over the seam.</param>
/// <param name="keys">The key encoding under the provider's prefix.</param>
/// <param name="watches">The watches that a wait follows until the session has ended.</param>
/// <param name="logger">The logger of a revoke that failed after an opening did.</param>
/// <exception cref="ArgumentNullException">
/// The server, the leases, the keys, the watches or the logger is null.
/// </exception>
// ADR-1013 rule 1, ADR-1050 rules 1 and 2, ADR-1051 rule 8 and ADR-1061.
internal class EtcdSessionService(
    EtcdServer server,
    EtcdLeases leases,
    EtcdKeys keys,
    EtcdWatches watches,
    ILogger<EtcdSessionService> logger
) : ISessionService
{
    /// <summary>
    /// The message of the failure when the marker key of a new session already exists.
    /// </summary>
    public const string MarkerTakenMessage =
        "The marker key of the new etcd session already exists, so the session was not opened.";

    /// <summary>
    /// Gets the seam to etcd.
    /// </summary>
    private EtcdServer Server { get; } = server ?? throw new ArgumentNullException(nameof(server));

    /// <summary>
    /// Gets the lease layer over the seam.
    /// </summary>
    private EtcdLeases Leases { get; } = leases ?? throw new ArgumentNullException(nameof(leases));

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    private EtcdKeys Keys { get; } = keys ?? throw new ArgumentNullException(nameof(keys));

    /// <summary>
    /// Gets the watches that a wait follows until the session has ended.
    /// </summary>
    private EtcdWatches Watches { get; } =
        watches ?? throw new ArgumentNullException(nameof(watches));

    /// <summary>
    /// Gets the logger of a revoke that failed after an opening did.
    /// </summary>
    private ILogger<EtcdSessionService> Logger { get; } =
        logger ?? throw new ArgumentNullException(nameof(logger));

    /// <inheritdoc />
    /// <remarks>
    /// The operation grants a lease of the time to live in whole seconds, at least 2, then creates the session's marker
    /// key with it in one transaction. When that transaction fails or doesn't create the marker, it revokes the lease
    /// before it throws, unless etcd answered that the lease had ended already.
    /// </remarks>
    public async ValueTask<SessionGrant> OpenAsync(
        Keyspace keyspace,
        TimeToLive timeToLive,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(keyspace);
        ArgumentNullException.ThrowIfNull(timeToLive);
        EtcdCall.Check(options, cancellationToken);

        var seconds = EtcdLeaseTerm.ToSeconds(timeToLive.Duration);
        var lease = await Leases.GrantAsync(seconds, cancellationToken).ConfigureAwait(false);
        var id = EtcdSessionIds.Format(lease.Id);
        var marker = Keys.ForSession(keyspace, id);

        bool created;
        try
        {
            created = await CreateMarkerAsync(marker, lease.Id, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (EtcdLeaseNotFoundException exception)
        {
            throw new CoordinationException(
                CoordinationErrorCodes.Unavailable,
                outcomeUnknown: false,
                EtcdLeases.LeaseEndedMessage,
                exception
            );
        }
        catch
        {
            await RevokeAfterFailureAsync(lease.Id, CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        if (!created)
        {
            await RevokeAfterFailureAsync(lease.Id, CancellationToken.None).ConfigureAwait(false);
            throw new CoordinationException(
                CoordinationErrorCodes.Unavailable,
                outcomeUnknown: false,
                MarkerTakenMessage
            );
        }

        // etcd grants at least the seconds it is asked for, so the larger of the two is the lease's time to live.
        var granted = Math.Max(lease.GrantedSeconds, seconds);
        var duration = TimeSpan.FromSeconds(granted);
        var session = EtcdSessionIds.Create(keyspace, lease.Id);
        var grantedTimeToLive = new TimeToLive(duration);

        return new SessionGrant(session, grantedTimeToLive);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one keep-alive of the session's lease. A session id the provider never issued is ended.
    /// </remarks>
    public async ValueTask<KeepAliveResult> KeepAliveAsync(
        SessionId session,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(session);
        EtcdCall.Check(options, cancellationToken);

        if (!EtcdSessionIds.TryParse(session, session.Keyspace, out var lease))
        {
            return KeepAliveResult.Ended;
        }

        var renewed = await Leases.KeepAliveAsync(lease, cancellationToken).ConfigureAwait(false);
        if (renewed is not { } seconds)
        {
            return KeepAliveResult.Ended;
        }

        var duration = TimeSpan.FromSeconds(seconds);
        var timeToLive = new TimeToLive(duration);
        return KeepAliveResult.Renewed(timeToLive);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one revoke of the session's lease, which deletes every key bound to the session. A lease that
    /// etcd no longer knows has ended already, and a session id the provider never issued sends nothing.
    /// </remarks>
    public async ValueTask CloseAsync(
        SessionId session,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(session);
        EtcdCall.Check(options, cancellationToken);

        if (!EtcdSessionIds.TryParse(session, session.Keyspace, out var lease))
        {
            return;
        }

        await Leases.RevokeAsync(lease, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The wait reads the session's marker key, and while the key is present, watches it from the read's revision
    /// until etcd deletes it, so the wait ends at the deletion. A session id the provider never issued has ended.
    /// </remarks>
    public async ValueTask WaitForEndAsync(
        SessionId session,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(session);
        EtcdCall.Check(options, cancellationToken);

        if (!EtcdSessionIds.TryParse(session, session.Keyspace, out _))
        {
            return;
        }

        var marker = Keys.ForSession(session.Keyspace, session.Value);
        var range = new EtcdWatchRange(marker, null);
        await Watches
            .WaitForDeletionAsync(
                range,
                token => Watches.ReadPresentRevisionAsync(range, token),
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Creates a session's marker key, attached to the session's lease, unless the key exists.
    /// </summary>
    /// <param name="marker">The etcd key of the marker.</param>
    /// <param name="lease">The ID of the session's lease.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>True when the marker was created; false when it exists.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    private async ValueTask<bool> CreateMarkerAsync(
        byte[] marker,
        long lease,
        CancellationToken cancellationToken
    )
    {
        var value = EtcdStates.WriteMarker();
        var put = new EtcdPutRequest
        {
            Key = marker,
            Value = value,
            Lease = lease,
        };
        var request = new EtcdTxnRequest
        {
            Compare = [EtcdCompares.Absent(marker)],
            Success = [new EtcdRequestOp { RequestPut = put }],
        };

        var response = await Server.TxnAsync(request, cancellationToken).ConfigureAwait(false);

        return response.Succeeded;
    }

    /// <summary>
    /// Revokes the lease of a session that failed to open, so its marker never outlives the failure. A revoke that
    /// fails is logged, and leaves the lease to end with its time to live.
    /// </summary>
    /// <param name="lease">The ID of the lease.</param>
    /// <param name="cancellationToken">
    /// The token that cancels the revoke, which the callers pass as none, so a canceled opening still revokes.
    /// </param>
    private async ValueTask RevokeAfterFailureAsync(long lease, CancellationToken cancellationToken)
    {
        try
        {
            await Leases.RevokeAsync(lease, cancellationToken).ConfigureAwait(false);
        }
        catch (CoordinationException exception)
        {
            // The caller gets the failure that ended the opening, so this one is only logged.
            Logger.SessionLeaseRevokeFailed(exception);
        }
    }
}
