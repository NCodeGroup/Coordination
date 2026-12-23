// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Logging;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Logging;
using NCode.Coordination.Etcd.Records;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Tallies;

/// <summary>
/// The turns that groups of calls take to write tallies that other provider instances contend for: a group puts a key
/// under each of its tallies, and its turn comes once no earlier key is left under any of them.
/// </summary>
/// <param name="server">The seam to etcd.</param>
/// <param name="leases">The lease layer over the seam.</param>
/// <param name="conflicts">The pauses between two looks at the turns that wait.</param>
/// <param name="tokens">The source of the tokens that name the turns.</param>
/// <param name="time">The clock that a wait for a turn is bounded on.</param>
/// <param name="logger">The logger of a turn that could not be given up.</param>
/// <exception cref="ArgumentNullException">A parameter is null.</exception>
/// <remarks>
/// One revision creates every key of a turn, so the turns are in one order under every tally, and two groups that
/// share several tallies never wait for each other.
/// </remarks>
// ADR-1060 rules 5 to 8, and ADR-1061.
internal class EtcdTurns(
    EtcdServer server,
    EtcdLeases leases,
    EtcdConflicts conflicts,
    IEtcdTokens tokens,
    TimeProvider time,
    ILogger<EtcdTurns> logger
)
{
    /// <summary>
    /// The message of the failure when a group's turn does not come in time.
    /// </summary>
    public const string TimeoutMessage =
        "Other writers held the turn to write a counter or sequence for as long as a request may take, so nothing was"
        + " written.";

    /// <summary>
    /// Gets the shortest lease etcd grants.
    /// </summary>
    private static TimeSpan ShortestLease { get; } =
        TimeSpan.FromSeconds(EtcdLeaseTerm.MinimumSeconds);

    /// <summary>
    /// Gets how long the keys of a turn last unless the group deletes them: the shortest lease etcd grants, so a
    /// process that dies holds the tallies up no longer.
    /// </summary>
    public static TimeToLive Lifetime { get; } = new(ShortestLease);

    /// <summary>
    /// Gets how much each earlier turn adds to the ceiling of the random pause before the next look.
    /// </summary>
    public static TimeSpan PausePerTurn { get; } = TimeSpan.FromMilliseconds(3);

    /// <summary>
    /// Gets the seam to etcd.
    /// </summary>
    private EtcdServer Server { get; } = server ?? throw new ArgumentNullException(nameof(server));

    /// <summary>
    /// Gets the lease layer over the seam.
    /// </summary>
    private EtcdLeases Leases { get; } = leases ?? throw new ArgumentNullException(nameof(leases));

    /// <summary>
    /// Gets the pauses between two looks at the turns that wait.
    /// </summary>
    private EtcdConflicts Conflicts { get; } =
        conflicts ?? throw new ArgumentNullException(nameof(conflicts));

    /// <summary>
    /// Gets the source of the tokens that name the turns.
    /// </summary>
    private IEtcdTokens Tokens { get; } = tokens ?? throw new ArgumentNullException(nameof(tokens));

    /// <summary>
    /// Gets the clock that a wait for a turn is bounded on.
    /// </summary>
    private TimeProvider Time { get; } = time ?? throw new ArgumentNullException(nameof(time));

    /// <summary>
    /// Gets the logger of a turn that could not be given up.
    /// </summary>
    private ILogger<EtcdTurns> Logger { get; } =
        logger ?? throw new ArgumentNullException(nameof(logger));

    /// <summary>
    /// Waits for a group's turn to write its tallies, and reads them as they are once it comes.
    /// </summary>
    /// <param name="tallies">The tallies, which this method loads.</param>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>The turn, which a write that holds spends and <see cref="GiveUpAsync"/> gives up otherwise.</returns>
    /// <exception cref="CoordinationException">
    /// A request failed, or the turn didn't come within the request timeout.
    /// </exception>
    public async ValueTask<EtcdTurn> TakeAsync(
        List<EtcdTally> tallies,
        CancellationToken cancellationToken
    )
    {
        using var timeout = new CancellationTokenSource(Server.Settings.RequestTimeout, Time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            timeout.Token
        );

        while (true)
        {
            KeySegment token = Tokens.NextOwnerToken();
            var names = new byte[tallies.Count][];
            for (var position = 0; position < names.Length; position++)
            {
                names[position] = tallies[position].TurnName(token);
            }

            try
            {
                // The keys end with their lease when the wait outlasts it, and the group then takes a later turn.
                var turn = await WaitAsync(tallies, names, linked.Token).ConfigureAwait(false);
                if (turn is not null)
                {
                    return turn;
                }
            }
            catch (OperationCanceledException exception)
                when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                await GiveUpAsync(names, CancellationToken.None).ConfigureAwait(false);
                throw new CoordinationException(
                    CoordinationErrorCodes.Unavailable,
                    outcomeUnknown: false,
                    TimeoutMessage,
                    exception
                );
            }
            catch
            {
                await GiveUpAsync(names, CancellationToken.None).ConfigureAwait(false);
                throw;
            }
        }
    }

    /// <summary>
    /// Deletes the keys of a turn that no write spent, so the next group's turn comes at once. A delete that fails is
    /// logged, and etcd deletes the keys as their lease ends.
    /// </summary>
    /// <param name="names">The etcd keys of the turn.</param>
    /// <param name="cancellationToken">
    /// The token that cancels the delete, which the callers pass as none, so a canceled group still gives up its turn.
    /// </param>
    /// <returns>A task that completes once the keys are deleted or the failure is logged.</returns>
    public async ValueTask GiveUpAsync(byte[][] names, CancellationToken cancellationToken)
    {
        var request = EtcdTallyRequests.Leave(names);
        try
        {
            await Server.TxnAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (CoordinationException exception)
        {
            Logger.TurnReleaseFailed(exception);
        }
    }

    /// <summary>
    /// Puts the keys of a turn and looks at the turns that wait until none is earlier.
    /// </summary>
    /// <param name="tallies">The tallies, which this method loads.</param>
    /// <param name="names">The etcd key of the turn under each tally, in the order of the tallies.</param>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>The turn once it comes, or null when a key of the turn ended before.</returns>
    /// <exception cref="CoordinationException">A request failed.</exception>
    private async ValueTask<EtcdTurn?> WaitAsync(
        List<EtcdTally> tallies,
        byte[][] names,
        CancellationToken cancellationToken
    )
    {
        var response = await Leases
            .AttachAsync(
                Lifetime,
                (lease, token) =>
                {
                    var join = EtcdTallyRequests.Join(tallies, names, lease);
                    return Server.TxnAsync(join, token);
                },
                cancellationToken
            )
            .ConfigureAwait(false);
        var revision = EtcdRecordRequests.RevisionOf(response.Header, write: false).Value;
        var first = names.Length;

        while (true)
        {
            if (CountEarlier(response, first, names.Length, revision) is not { } earlier)
            {
                return null;
            }

            if (earlier == 0)
            {
                EtcdTallyRequests.Load(response, tallies);
                return new EtcdTurn(names, revision);
            }

            var ceiling = PausePerTurn * earlier;
            await Conflicts.PauseAsync(ceiling, cancellationToken).ConfigureAwait(false);

            var look = EtcdTallyRequests.Look(tallies);
            response = await Server.ReadTxnAsync(look, cancellationToken).ConfigureAwait(false);
            first = 0;
        }
    }

    /// <summary>
    /// Counts the turns that come before a group's own.
    /// </summary>
    /// <param name="response">The answer that holds the turns that wait under each tally.</param>
    /// <param name="first">The index of the first tally's turns among the answer's results.</param>
    /// <param name="count">The number of tallies.</param>
    /// <param name="revision">The revision that created the group's own keys.</param>
    /// <returns>
    /// The most earlier turns that wait under one tally, or null when a key of the group's own turn is gone.
    /// </returns>
    /// <exception cref="CoordinationException">The answer lacks a range that the request asked for.</exception>
    private static int? CountEarlier(EtcdTxnResponse response, int first, int count, long revision)
    {
        var most = 0;
        for (var index = first; index < first + count; index++)
        {
            var range = EtcdTallyRequests.RangeAt(response, index);
            var earlier = 0;
            var isPresent = false;
            foreach (var turn in range.Kvs)
            {
                if (turn.CreateRevision == revision)
                {
                    isPresent = true;
                }
                else if (turn.CreateRevision < revision)
                {
                    earlier++;
                }
            }

            if (!isPresent)
            {
                return null;
            }

            most = Math.Max(most, earlier);
        }

        return most;
    }
}
