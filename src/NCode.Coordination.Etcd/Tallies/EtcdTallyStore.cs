// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Server;

namespace NCode.Coordination.Etcd.Tallies;

/// <summary>
/// Applies a group of calls to etcd in one transaction that holds only while no other writer changed what the group
/// read: its first attempts write whenever no turn waits, and each later one takes a turn first.
/// </summary>
/// <param name="server">The seam to etcd.</param>
/// <param name="leases">The lease layer over the seam.</param>
/// <param name="conflicts">The loop that repeats an attempt that another writer's change stopped.</param>
/// <param name="turns">The turns that groups take once others contend.</param>
/// <exception cref="ArgumentNullException">A parameter is null.</exception>
// ADR-1048 rule 4 and ADR-1060 rules 2 and 5.
internal class EtcdTallyStore(
    EtcdServer server,
    EtcdLeases leases,
    EtcdConflicts conflicts,
    EtcdTurns turns
)
{
    /// <summary>
    /// The attempts that a group makes before it takes a turn.
    /// </summary>
    public const int AttemptsBeforeTurn = 3;

    /// <summary>
    /// Gets the seam to etcd.
    /// </summary>
    private EtcdServer Server { get; } = server ?? throw new ArgumentNullException(nameof(server));

    /// <summary>
    /// Gets the lease layer over the seam.
    /// </summary>
    private EtcdLeases Leases { get; } = leases ?? throw new ArgumentNullException(nameof(leases));

    /// <summary>
    /// Gets the loop that repeats an attempt that another writer's change stopped.
    /// </summary>
    private EtcdConflicts Conflicts { get; } =
        conflicts ?? throw new ArgumentNullException(nameof(conflicts));

    /// <summary>
    /// Gets the turns that groups take once others contend.
    /// </summary>
    private EtcdTurns Turns { get; } = turns ?? throw new ArgumentNullException(nameof(turns));

    /// <summary>
    /// Applies a group's calls.
    /// </summary>
    /// <param name="group">The group, whose tallies hold the counts that etcd last answered.</param>
    /// <param name="cancellationToken">The token that cancels the group.</param>
    /// <returns>The plan that etcd holds, with the result of each call.</returns>
    /// <exception cref="CoordinationException">
    /// A request failed, the group's turn didn't come in time, or every attempt met a change by another writer.
    /// </exception>
    public async ValueTask<EtcdTallyPlan> ApplyAsync(
        EtcdTallyGroup group,
        CancellationToken cancellationToken
    )
    {
        var attempts = 0;

        return await Conflicts
            .RunAsync(
                token =>
                {
                    attempts++;
                    return attempts > AttemptsBeforeTurn
                        ? AttemptInTurnAsync(group, token)
                        : AttemptAsync(group, null, token);
                },
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Makes one attempt to apply a group once its turn has come.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <param name="cancellationToken">The token that cancels the group.</param>
    /// <returns>Whether the attempt held, and its plan.</returns>
    /// <exception cref="CoordinationException">A request failed, or the turn didn't come in time.</exception>
    private async ValueTask<(bool Done, EtcdTallyPlan Plan)> AttemptInTurnAsync(
        EtcdTallyGroup group,
        CancellationToken cancellationToken
    )
    {
        var turn = await Turns.TakeAsync(group.Tallies, cancellationToken).ConfigureAwait(false);
        try
        {
            return await AttemptAsync(group, turn, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (!turn.IsSpent)
            {
                await Turns.GiveUpAsync(turn.Names, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Makes one attempt to apply a group: reads the tallies whose counts aren't known, decides the group's plan and
    /// writes it.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <param name="turn">The group's turn, or null for an attempt without one.</param>
    /// <param name="cancellationToken">The token that cancels the group.</param>
    /// <returns>Whether the attempt held, and its plan.</returns>
    /// <exception cref="CoordinationException">A request failed.</exception>
    private async ValueTask<(bool Done, EtcdTallyPlan Plan)> AttemptAsync(
        EtcdTallyGroup group,
        EtcdTurn? turn,
        CancellationToken cancellationToken
    )
    {
        var isRead = !group.IsKnown;
        if (isRead)
        {
            await ReadAsync(group, cancellationToken).ConfigureAwait(false);
        }

        var plan = new EtcdTallyPlan(group.Calls);
        if (!plan.HasWrites && !isRead)
        {
            // No write checks a plan that writes nothing, so it is decided on counts read since the calls came.
            await ReadAsync(group, cancellationToken).ConfigureAwait(false);
            plan = new EtcdTallyPlan(group.Calls);
        }

        if (!plan.HasWrites)
        {
            return (true, plan);
        }

        var isWritten = await WriteAsync(group, plan, turn, cancellationToken)
            .ConfigureAwait(false);

        return (isWritten, plan);
    }

    /// <summary>
    /// Reads the tallies of a group in one transaction that only reads.
    /// </summary>
    /// <param name="group">The group, whose tallies this method loads.</param>
    /// <param name="cancellationToken">The token that cancels the group.</param>
    /// <returns>A task that completes once the tallies are loaded.</returns>
    /// <exception cref="CoordinationException">
    /// The request failed, or etcd answered without a range that the read asked for.
    /// </exception>
    private async ValueTask ReadAsync(EtcdTallyGroup group, CancellationToken cancellationToken)
    {
        var request = EtcdTallyRequests.Read(group.Tallies);
        var response = await Server.ReadTxnAsync(request, cancellationToken).ConfigureAwait(false);

        EtcdTallyRequests.Load(response, group.Tallies);
    }

    /// <summary>
    /// Writes a plan, attaching each tally that it creates to a lease of the tally's time to live.
    /// </summary>
    /// <param name="group">The group, whose tallies this method records as etcd holds them.</param>
    /// <param name="plan">The plan.</param>
    /// <param name="turn">The group's turn, or null for a write without one.</param>
    /// <param name="cancellationToken">The token that cancels the group.</param>
    /// <returns>True when the write held; false when another writer changed a tally or a turn waits.</returns>
    /// <exception cref="CoordinationException">
    /// A request to grant a lease or the write failed, or a lease ended before the write reached it twice.
    /// </exception>
    private async ValueTask<bool> WriteAsync(
        EtcdTallyGroup group,
        EtcdTallyPlan plan,
        EtcdTurn? turn,
        CancellationToken cancellationToken
    )
    {
        var timesToLive = new List<TimeToLive>(plan.Changes.Count);
        foreach (var change in plan.Changes)
        {
            if (change is { IsWrite: true, Tally.Revision: 0, TimeToLive: { } timeToLive })
            {
                timesToLive.Add(timeToLive);
            }
        }

        var response = await Leases
            .AttachEachAsync(
                timesToLive,
                (granted, token) =>
                {
                    var write = EtcdTallyRequests.Write(group.Tallies, plan, granted, turn);
                    return Server.TxnAsync(write, token);
                },
                cancellationToken
            )
            .ConfigureAwait(false);
        if (!response.Succeeded)
        {
            EtcdTallyRequests.Load(response, group.Tallies);
            return false;
        }

        turn?.IsSpent = true;
        foreach (var change in plan.Changes)
        {
            if (change.IsWrite)
            {
                change.Tally.Store(change.Sum, response.Header?.Revision);
            }
        }

        return true;
    }
}
