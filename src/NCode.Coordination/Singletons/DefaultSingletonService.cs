// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NCode.Coordination.Logging;
using NCode.Coordination.Recipes;

namespace NCode.Coordination.Singletons;

/// <summary>
/// Runs work on the leader of a role, with an election for the role and a watch that cancels the work when the
/// leadership ends.
/// </summary>
/// <param name="elections">The election operations the singleton is built on.</param>
/// <param name="logger">The logger of the resignations and watches that fail.</param>
// ADR-1062 rules 1 and 4.
internal class DefaultSingletonService(
    IElectionService elections,
    ILogger<DefaultSingletonService> logger
) : ISingletonService
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DefaultSingletonService"/> class that logs nothing, for a host that
    /// registers no logging.
    /// </summary>
    /// <param name="elections">The election operations the singleton is built on.</param>
    public DefaultSingletonService(IElectionService elections)
        : this(elections, NullLogger<DefaultSingletonService>.Instance) { }

    /// <summary>
    /// Gets the election operations that choose and watch the leader of a role.
    /// </summary>
    private IElectionService Elections { get; } = elections;

    /// <summary>
    /// Gets the logger of the resignations and watches that fail.
    /// </summary>
    private ILogger Logger { get; } = logger;

    /// <inheritdoc />
    public async ValueTask<bool> RunAsync(
        CoordinationKey role,
        SingletonCandidate candidate,
        Func<Leadership, CancellationToken, ValueTask> work,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(role);
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(work);

        var terms = LeaseTerms.ForSession(candidate.Session);

        while (true)
        {
            var result = await Elections
                .TryLeadAsync(role, candidate.Value, terms, options, cancellationToken)
                .ConfigureAwait(false);

            if (result.Status == ElectionStatus.SessionEnded)
            {
                return false;
            }

            if (!result.IsElected)
            {
                await WaitForNoLeaderAsync(role, options, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var leadership = result.Leadership;

            using var lost = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var monitor = MonitorAsync(role, leadership, lost, options).AsTask();

            try
            {
                await work(leadership, lost.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
                when (lost.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                var ended = await StopAsync(lost, monitor).ConfigureAwait(false);
                if (!ended)
                {
                    // The leadership ended while the work ran: campaign again.
                    continue;
                }

                await ResignQuietlyAsync(leadership, options, CancellationToken.None)
                    .ConfigureAwait(false);
                throw new InvalidOperationException(RecipeMessages.WatchEnded);
            }
            catch
            {
                _ = await StopAsync(lost, monitor).ConfigureAwait(false);
                await ResignQuietlyAsync(leadership, options, CancellationToken.None)
                    .ConfigureAwait(false);
                throw;
            }

            _ = await StopAsync(lost, monitor).ConfigureAwait(false);
            await ResignQuietlyAsync(leadership, options, CancellationToken.None)
                .ConfigureAwait(false);
            return true;
        }
    }

    /// <summary>
    /// Waits until the role has no leader.
    /// </summary>
    /// <param name="role">The role to watch.</param>
    /// <param name="options">Options for the watch, or null for none.</param>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>A task that completes when the role has no leader.</returns>
    private async ValueTask WaitForNoLeaderAsync(
        CoordinationKey role,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        await foreach (
            var view in Elections.WatchAsync(role, options, cancellationToken).ConfigureAwait(false)
        )
        {
            if (view.Leader is null)
            {
                return;
            }
        }

        throw new InvalidOperationException(RecipeMessages.WatchEnded);
    }

    /// <summary>
    /// Watches a role and cancels the source when the role shows another leader or none.
    /// </summary>
    /// <param name="role">The role to watch.</param>
    /// <param name="leadership">The leadership to vouch for.</param>
    /// <param name="lost">The source to cancel when the leadership ends, whose token also stops the watch.</param>
    /// <param name="options">Options for the watch, or null for none.</param>
    /// <returns>True when the watch ended without a failure, which the contracts never do; otherwise false.</returns>
    private async ValueTask<bool> MonitorAsync(
        CoordinationKey role,
        Leadership leadership,
        CancellationTokenSource lost,
        OperationOptions? options
    )
    {
        try
        {
            await foreach (
                var view in Elections.WatchAsync(role, options, lost.Token).ConfigureAwait(false)
            )
            {
                if (view.Leader is null || view.Leader.Term != leadership.Leader.Term)
                {
                    await lost.CancelAsync().ConfigureAwait(false);
                    return false;
                }
            }

            // An ended watch cannot vouch for the leadership.
            await lost.CancelAsync().ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (lost.IsCancellationRequested)
        {
            // The work finished, or the leadership ended, or the call was cancelled.
            return false;
        }
        catch (CoordinationException exception)
        {
            // A failed watch cannot vouch for the leadership.
            Logger.LeadershipWatchFailed(exception);
            await lost.CancelAsync().ConfigureAwait(false);
            return false;
        }
    }

    /// <summary>
    /// Stops the monitor and waits for it.
    /// </summary>
    /// <param name="lost">The source whose cancellation stops the monitor.</param>
    /// <param name="monitor">The monitor to wait for.</param>
    /// <returns>True when the monitor's watch ended without a failure; otherwise false.</returns>
    private static async ValueTask<bool> StopAsync(CancellationTokenSource lost, Task<bool> monitor)
    {
        await lost.CancelAsync().ConfigureAwait(false);
        return await monitor.ConfigureAwait(false);
    }

    /// <summary>
    /// Gives up a leadership, treating a provider failure as the leadership ending with its session, and logging the
    /// failure.
    /// </summary>
    /// <param name="leadership">The leadership to give up.</param>
    /// <param name="options">Options for the call, or null for none.</param>
    /// <param name="cancellationToken">
    /// The token that cancels the call; the run passes none, so a cancelled run still gives up its leadership.
    /// </param>
    /// <returns>True when the leadership was given up; false when it was not, or the provider failed.</returns>
    private async ValueTask<bool> ResignQuietlyAsync(
        Leadership leadership,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await Elections
                .ResignAsync(leadership, options, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (CoordinationException exception)
        {
            // The leadership still ends with its session.
            Logger.LeadershipResignFailed(exception);
            return false;
        }
    }
}
