// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics.CodeAnalysis;
using NCode.Coordination.Etcd.Keys;

namespace NCode.Coordination.Etcd.Tallies;

/// <summary>
/// Adds to counters or sequences: the calls of this provider instance that share a tally wait while a transaction
/// writes it, then go together in the next one, so only other instances contend for a tally in etcd.
/// </summary>
/// <param name="store">The store that applies a group of calls to etcd.</param>
/// <param name="keys">The key encoding under the provider's prefix.</param>
/// <param name="kind">The primitive whose counts the tallies hold.</param>
/// <param name="maxRequestBytes">The most bytes of keys and values that a request may carry.</param>
/// <exception cref="ArgumentNullException">The store, the encoding or the kind is null.</exception>
// ADR-1060 rules 1 to 4.
internal class EtcdTallies(
    EtcdTallyStore store,
    EtcdKeys keys,
    EtcdTallyKind kind,
    long maxRequestBytes
)
{
    /// <summary>
    /// Gets the store that applies a group of calls to etcd.
    /// </summary>
    private EtcdTallyStore Store { get; } = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    private EtcdKeys Keys { get; } = keys ?? throw new ArgumentNullException(nameof(keys));

    /// <summary>
    /// Gets the primitive whose counts the tallies hold.
    /// </summary>
    private EtcdTallyKind Kind { get; } = kind ?? throw new ArgumentNullException(nameof(kind));

    /// <summary>
    /// Gets the lock that guards the claimed tallies and the waiting calls.
    /// </summary>
    private Lock Gate { get; } = new();

    /// <summary>
    /// Gets the tallies that a waiting call or a group adds to, by key.
    /// </summary>
    private Dictionary<CoordinationKey, EtcdTally> Claimed { get; } = [];

    /// <summary>
    /// Gets the calls that wait for a group, in the order they came.
    /// </summary>
    private LinkedList<EtcdTallyCall> Waiting { get; } = [];

    /// <summary>
    /// Applies a call's steps in one atomic step.
    /// </summary>
    /// <param name="steps">The additions, applied in order until one takes its tally past its limit.</param>
    /// <param name="cancellationToken">
    /// The token that ends the wait for the outcome. A call canceled before its group starts adds nothing, and one
    /// canceled later may have.
    /// </param>
    /// <returns>The count after each step that applied, and the index of the step that passed its limit.</returns>
    /// <exception cref="CoordinationException">
    /// The request that carried the call failed, or a sum would pass <see cref="long.MaxValue"/>, which applies
    /// nothing.
    /// </exception>
    /// <exception cref="OperationCanceledException">The token is canceled.</exception>
    public async ValueTask<CounterBatchResult> AddAsync(
        EtcdTallyStep[] steps,
        CancellationToken cancellationToken
    )
    {
        var call = new EtcdTallyCall(steps, cancellationToken);
        if (TryStart(call, out var group))
        {
            // Nothing awaits the group: it settles each of its calls, and outlives a caller that cancels.
            _ = RunAsync(group, CancellationToken.None).AsTask();
        }

        return await call.Outcome.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Claims a call's tallies, and starts a group of the call alone when no other call claims one of them.
    /// </summary>
    /// <param name="call">The call, which waits when no group starts.</param>
    /// <param name="group">The group to run, when one starts.</param>
    /// <returns>True when a group starts.</returns>
    private bool TryStart(EtcdTallyCall call, [NotNullWhen(true)] out EtcdTallyGroup? group)
    {
        using var scope = Gate.EnterScope();

        var isFree = true;
        foreach (var step in call.Steps)
        {
            if (!Claimed.TryGetValue(step.Key, out var tally))
            {
                tally = new EtcdTally(step.Key, Keys, Kind.Tag);
                Claimed.Add(step.Key, tally);
            }

            call.StepTallies.Add(tally);
            if (!call.Tallies.Contains(tally))
            {
                isFree &= tally.Claims == 0;
                tally.Claims++;
                call.Tallies.Add(tally);
            }
        }

        if (!isFree)
        {
            Waiting.AddLast(call);
            group = null;
            return false;
        }

        group = new EtcdTallyGroup();
        group.Add(call);
        group.Start();
        return true;
    }

    /// <summary>
    /// Applies a group, settles its calls and starts the groups that waited for its tallies.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <param name="cancellationToken">
    /// The token that cancels the group, which the callers pass as none, so one caller's cancellation never stops the
    /// others' calls.
    /// </param>
    /// <returns>A task that completes once the calls are settled, and never fails.</returns>
    private async ValueTask RunAsync(EtcdTallyGroup group, CancellationToken cancellationToken)
    {
        EtcdTallyPlan? plan = null;
        Exception? failure = null;
        try
        {
            plan = await Store.ApplyAsync(group, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            failure = exception;
            group.Forget();
        }

        var next = Finish(group);

        for (var position = 0; position < group.Calls.Count; position++)
        {
            var call = group.Calls[position];
            if (failure is not null)
            {
                call.Fail(failure);
            }
            else if (plan?.Results[position] is { } result)
            {
                call.Complete(result);
            }
            else
            {
                var overflow = new CoordinationException(
                    CoordinationErrorCodes.LimitExceeded,
                    outcomeUnknown: false,
                    Kind.OverflowMessage
                );
                call.Fail(overflow);
            }
        }

        foreach (var waited in next)
        {
            RunInContext(waited);
        }
    }

    /// <summary>
    /// Runs a group in the execution context of its first call, so the group's requests belong to that call's trace
    /// and not to one of the group before.
    /// </summary>
    /// <param name="group">The group.</param>
    private void RunInContext(EtcdTallyGroup group)
    {
        if (group.Calls[0].Context is not { } context)
        {
            _ = RunAsync(group, CancellationToken.None).AsTask();
            return;
        }

        ExecutionContext.Run(
            context,
            _ => _ = RunAsync(group, CancellationToken.None).AsTask(),
            null
        );
    }

    /// <summary>
    /// Lets go of a group's tallies and forms the groups that can start, in the order the calls came.
    /// </summary>
    /// <param name="group">The group that ended.</param>
    /// <returns>The groups to run, which share no tally.</returns>
    private EtcdTallyGroup[] Finish(EtcdTallyGroup group)
    {
        using var scope = Gate.EnterScope();

        foreach (var tally in group.Tallies)
        {
            tally.Group = null;
        }

        foreach (var call in group.Calls)
        {
            Release(call);
        }

        // Most groups end with no call waiting, and then need neither collection.
        if (Waiting.Count == 0)
        {
            return [];
        }

        List<EtcdTallyGroup> formed = [];
        HashSet<EtcdTally> passed = [];
        var node = Waiting.First;
        while (node is not null)
        {
            var current = node;
            var call = node.Value;
            node = node.Next;

            if (call.IsCanceled)
            {
                Waiting.Remove(current);
                Release(call);
            }
            else if (TryPlace(call, passed, formed))
            {
                Waiting.Remove(current);
            }
            else
            {
                // A later call never writes a tally before an earlier one that waits for it.
                passed.UnionWith(call.Tallies);
            }
        }

        foreach (var waited in formed)
        {
            waited.Start();
        }

        return formed.ToArray();
    }

    /// <summary>
    /// Adds a waiting call to the forming group that holds one of its tallies, or to one of its own when none does.
    /// </summary>
    /// <param name="call">The call.</param>
    /// <param name="passed">The tallies that an earlier call still waits for.</param>
    /// <param name="formed">The groups that are forming, which this method adds to.</param>
    /// <returns>
    /// True when the call is in a group; false when a tally is held by a started group or passed by, when two forming
    /// groups hold its tallies, or when the group has no room.
    /// </returns>
    private bool TryPlace(
        EtcdTallyCall call,
        HashSet<EtcdTally> passed,
        List<EtcdTallyGroup> formed
    )
    {
        EtcdTallyGroup? group = null;
        foreach (var tally in call.Tallies)
        {
            if (passed.Contains(tally))
            {
                return false;
            }

            if (tally.Group is not { } holder)
            {
                continue;
            }

            if (holder.IsStarted || (group is not null && group != holder))
            {
                return false;
            }

            group = holder;
        }

        if (group is null)
        {
            group = new EtcdTallyGroup();
            formed.Add(group);
        }
        else if (!group.HasRoomFor(call, maxRequestBytes))
        {
            return false;
        }

        group.Add(call);
        return true;
    }

    /// <summary>
    /// Lets go of a call's claims, and of each tally that no other call claims.
    /// </summary>
    /// <param name="call">The call.</param>
    private void Release(EtcdTallyCall call)
    {
        foreach (var tally in call.Tallies)
        {
            tally.Claims--;
            if (tally.Claims == 0)
            {
                Claimed.Remove(tally.Key);
            }
        }
    }
}
