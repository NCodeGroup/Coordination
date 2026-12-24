// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Tallies;

/// <summary>
/// What a group of calls writes and returns, decided from the counts as etcd last answered them.
/// </summary>
/// <remarks>
/// The calls apply in order, each to the sums that the calls before it leave, exactly as if each ran alone. A call
/// stops after the first step that takes a tally past the step's limit, and a call whose sum would pass
/// <see cref="long.MaxValue"/> applies nothing.
/// </remarks>
// ADR-1060 rule 1.
internal sealed class EtcdTallyPlan
{
    /// <summary>
    /// Decides a plan.
    /// </summary>
    /// <param name="calls">The calls, in the order they apply, whose tallies' counts are known.</param>
    public EtcdTallyPlan(List<EtcdTallyCall> calls)
    {
        Results = new CounterBatchResult?[calls.Count];

        for (var position = 0; position < calls.Count; position++)
        {
            Results[position] = Apply(calls[position]);
        }
    }

    /// <summary>
    /// Gets the change of each tally that the calls read, by the tally.
    /// </summary>
    private Dictionary<EtcdTally, EtcdTallyChange> ChangesByTally { get; } = [];

    /// <summary>
    /// Gets the result of each call, in the order of the calls, or null for a call whose sum would pass
    /// <see cref="long.MaxValue"/>.
    /// </summary>
    public CounterBatchResult?[] Results { get; }

    /// <summary>
    /// Gets the change of each tally that the calls read, in the order they first read it.
    /// </summary>
    public List<EtcdTallyChange> Changes { get; } = [];

    /// <summary>
    /// Gets a value indicating whether the plan writes a tally.
    /// </summary>
    public bool HasWrites
    {
        get
        {
            foreach (var change in Changes)
            {
                if (change.IsWrite)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Applies one call to the sums that the calls before it leave.
    /// </summary>
    /// <param name="call">The call.</param>
    /// <returns>The call's result, or null when a sum would pass <see cref="long.MaxValue"/>.</returns>
    private CounterBatchResult? Apply(EtcdTallyCall call)
    {
        var steps = call.Steps;
        var counts = new List<long>(steps.Length);
        for (var position = 0; position < steps.Length; position++)
        {
            var step = steps[position];
            var change = ChangeOf(call.StepTallies[position]);
            if (!change.TryAdd(step))
            {
                TakeBack(call, position);
                return null;
            }

            counts.Add(change.Sum);
            if (change.Sum > step.Limit)
            {
                return new CounterBatchResult(counts) { ExceededIndex = position };
            }
        }

        return new CounterBatchResult(counts);
    }

    /// <summary>
    /// Takes back the steps that a call added before the one that can't be.
    /// </summary>
    /// <param name="call">The call.</param>
    /// <param name="count">How many of its steps were added.</param>
    private void TakeBack(EtcdTallyCall call, int count)
    {
        for (var position = 0; position < count; position++)
        {
            var change = ChangeOf(call.StepTallies[position]);
            change.Remove(call.Steps[position]);
        }
    }

    /// <summary>
    /// Gets the change of a tally, and records it as read when no step read it before.
    /// </summary>
    /// <param name="tally">The tally.</param>
    /// <returns>The change.</returns>
    private EtcdTallyChange ChangeOf(EtcdTally tally)
    {
        if (!ChangesByTally.TryGetValue(tally, out var change))
        {
            change = new EtcdTallyChange(tally);
            ChangesByTally.Add(tally, change);
            Changes.Add(change);
        }

        return change;
    }
}
