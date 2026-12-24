// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Tallies;

/// <summary>
/// Writes a group of calls in one transaction, repeats the transaction while another writer's change stops it, and
/// takes a turn once it has been stopped <see cref="AttemptsBeforeTurn"/> times.
/// </summary>
/// <typeparam name="TInput">The type of a call's input.</typeparam>
/// <typeparam name="TResult">The type of a call's result.</typeparam>
/// <param name="store">What the services of the primitives share.</param>
/// <param name="turns">The turns that an instance takes.</param>
/// <param name="tag">The tag of the kind's keys.</param>
/// <exception cref="ArgumentNullException">An argument is null.</exception>
// ADR-1064 rules 1 to 3.
internal abstract class ConsulTallyRunner<TInput, TResult>(
    ConsulStore store,
    ConsulTurns turns,
    string tag
)
{
    /// <summary>
    /// The number of attempts that may be stopped before the group takes a turn.
    /// </summary>
    public const int AttemptsBeforeTurn = 3;

    private const string TurnName = "turn";

    private const string NoTargetMessage = "A group writes at least one key.";

    /// <summary>
    /// Gets what the services of the primitives share.
    /// </summary>
    protected ConsulStore Store { get; } = store ?? throw new ArgumentNullException(nameof(store));

    private ConsulTurns Turns { get; } = turns ?? throw new ArgumentNullException(nameof(turns));

    private string Tag { get; } = tag ?? throw new ArgumentNullException(nameof(tag));

    /// <summary>
    /// Writes a group and completes each of its calls.
    /// </summary>
    /// <param name="calls">The calls of the group.</param>
    /// <param name="cancellationToken">The token that cancels the write.</param>
    /// <returns>A task that completes when every call has its outcome.</returns>
    /// <exception cref="CoordinationException">A request failed, or the attempts ran out.</exception>
    public async ValueTask RunAsync(
        IReadOnlyList<ConsulTallyCall<TInput, TResult>> calls,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(calls);

        var conflicts = Store.Conflicts;
        var takesTurns = conflicts.MaxAttempts > AttemptsBeforeTurn;
        var turnPath = TurnPathOf(calls);
        var tries = 0;
        ConsulTurn? turn = null;
        ConsulTallyResult<TResult>[] results;
        try
        {
            results = await conflicts
                .RunAsync(
                    async token =>
                    {
                        tries++;
                        if (takesTurns && turn is null && tries > AttemptsBeforeTurn)
                        {
                            turn = await Turns.TakeAsync(turnPath, token).ConfigureAwait(false);
                        }

                        // An attempt without the turn fails while another writer holds it, so it yields.
                        var guard = takesTurns
                            ? turn?.Check ?? ConsulOperations.CheckNotExists(turnPath)
                            : null;
                        var attempted = await TryAsync(calls, guard, token).ConfigureAwait(false);

                        return (attempted is not null, attempted ?? []);
                    },
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        finally
        {
            if (turn is not null)
            {
                await turn.GiveUpAsync().ConfigureAwait(false);
            }
        }

        for (var position = 0; position < calls.Count; position++)
        {
            results[position].Settle(calls[position]);
        }
    }

    /// <summary>
    /// Makes one attempt: reads what the group writes, decides each call in order, and writes in one transaction.
    /// </summary>
    /// <param name="calls">The calls of the group.</param>
    /// <param name="turnGuard">
    /// The check that the transaction starts with when turns are on: no one holds the turn, or this group does.
    /// </param>
    /// <param name="cancellationToken">The token that cancels the attempt.</param>
    /// <returns>The outcome of each call when the transaction held, or null when another writer's change stopped it.</returns>
    protected abstract ValueTask<ConsulTallyResult<TResult>[]?> TryAsync(
        IReadOnlyList<ConsulTallyCall<TInput, TResult>> calls,
        ConsulTxnKv? turnGuard,
        CancellationToken cancellationToken
    );

    private string TurnPathOf(IReadOnlyList<ConsulTallyCall<TInput, TResult>> calls)
    {
        ConsulTallyTarget? first = null;
        foreach (var call in calls)
        {
            foreach (var target in call.Targets)
            {
                if (first is null || string.CompareOrdinal(target.Path, first.Path) < 0)
                {
                    first = target;
                }
            }
        }

        if (first is null)
        {
            throw new InvalidOperationException(NoTargetMessage);
        }

        return Store.Keys.ForOwnKey(first.Key, Tag, TurnName);
    }
}
