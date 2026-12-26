// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Logging;
using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Logging;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Sessions;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Tallies;

/// <summary>
/// The turns that an instance takes to write counters, sequences or topics that other instances write too: a turn is
/// a key that a Consul session of the provider's own locks, and a session that ends gives its turn up.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <param name="time">The clock that a wait for a turn is bounded on.</param>
/// <param name="logger">The logger that records a turn that couldn't be given up.</param>
/// <exception cref="ArgumentNullException">The store, the clock or the logger is null.</exception>
// ADR-1064 rule 2.
internal sealed class ConsulTurns(ConsulStore store, TimeProvider time, ILogger<ConsulTurns> logger)
{
    /// <summary>
    /// The message of the failure when other writers held the turn for as long as a request may take.
    /// </summary>
    public const string TimeoutMessage =
        "Other writers held the turn to write a counter, a sequence or a topic for as long as a request may take, so nothing was written.";

    /// <summary>
    /// The message of the failure when Consul answers a session id that isn't one it can destroy.
    /// </summary>
    public const string ForeignIdMessage = "Consul answered a session id that isn't a GUID.";

    private const string SessionName = "ncode-coordination-turn";

    private static readonly TimeSpan FirstPauseCeiling = TimeSpan.FromMilliseconds(20);

    private static readonly TimeSpan LastPauseCeiling = TimeSpan.FromMilliseconds(200);

    private ConsulStore Store { get; } = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>
    /// Gets the clock that a wait for a turn is bounded on.
    /// </summary>
    private TimeProvider Time { get; } = time ?? throw new ArgumentNullException(nameof(time));

    private ILogger<ConsulTurns> Logger { get; } =
        logger ?? throw new ArgumentNullException(nameof(logger));

    /// <summary>
    /// Waits for the turn on a key, and takes it.
    /// </summary>
    /// <param name="turnPath">The path of the key that a session locks to hold the turn.</param>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>The turn, which its holder gives up when it has written.</returns>
    /// <exception cref="ArgumentNullException">The path is null.</exception>
    /// <exception cref="CoordinationException">
    /// A request failed, or other writers held the turn for as long as a request may take.
    /// </exception>
    public async ValueTask<ConsulTurn> TakeAsync(
        string turnPath,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(turnPath);

        using var timeout = new CancellationTokenSource(Store.Server.Settings.RequestTimeout, Time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            timeout.Token,
            cancellationToken
        );

        var create = new ConsulSessionCreateRequest
        {
            Name = SessionName,
            Ttl = ConsulSessionTerm.Format(ConsulSessionTerm.MinimumSeconds),
            Behavior = ConsulSessionCreateRequest.DeleteBehavior,
            LockDelay = ConsulSessionCreateRequest.NoLockDelay,
            NodeChecks = [],
        };

        string? session = null;
        try
        {
            session = await Store
                .Server.CreateSessionAsync(create, linked.Token)
                .ConfigureAwait(false);
            if (!ConsulSessionIds.IsId(session))
            {
                throw new CoordinationException(
                    CoordinationErrorCodes.Unavailable,
                    outcomeUnknown: false,
                    ForeignIdMessage
                );
            }

            var ceiling = FirstPauseCeiling;
            while (true)
            {
                var lockKey = ConsulOperations.Set(turnPath, [], 0);
                ConsulTxnKv[] operations = [ConsulOperations.Lock(lockKey, session)];
                var failed = await Store
                    .TransactAsync(operations, linked.Token)
                    .ConfigureAwait(false);
                if (failed == ConsulStore.Applied)
                {
                    return new ConsulTurn(turnPath, session, this);
                }

                await Store.Conflicts.PauseAsync(ceiling, linked.Token).ConfigureAwait(false);
                ceiling = ceiling * 2 > LastPauseCeiling ? LastPauseCeiling : ceiling * 2;
            }
        }
        catch (OperationCanceledException)
            when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            await DestroyAsync(session).ConfigureAwait(false);

            throw new CoordinationException(
                CoordinationErrorCodes.Unavailable,
                outcomeUnknown: false,
                TimeoutMessage
            );
        }
        catch
        {
            await DestroyAsync(session).ConfigureAwait(false);

            throw;
        }
    }

    /// <summary>
    /// Destroys a turn's session, which deletes its key.
    /// </summary>
    /// <param name="session">The session, or null when none was created.</param>
    /// <returns>A task that completes when the session is destroyed or Consul can't be asked.</returns>
    internal async ValueTask DestroyAsync(string? session)
    {
        if (session is null || !ConsulSessionIds.IsId(session))
        {
            return;
        }

        try
        {
            await Store
                .Server.DestroySessionAsync(session, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (CoordinationException exception)
        {
            // The turn ends with the session's time to live, so the failure only delays other writers.
            Logger.TurnNotGivenUp(exception);
        }
    }
}
