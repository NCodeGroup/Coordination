// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Tallies;

/// <summary>
/// What a plan means to write to one tally that it read.
/// </summary>
/// <param name="tally">The tally.</param>
internal sealed class EtcdTallyChange(EtcdTally tally)
{
    /// <summary>
    /// Gets the tally.
    /// </summary>
    public EtcdTally Tally { get; } = tally;

    /// <summary>
    /// Gets the count to write.
    /// </summary>
    public long Sum { get; private set; } = tally.Count;

    /// <summary>
    /// Gets the time to live of the first step that adds to the tally, or null when the tally never expires.
    /// </summary>
    public TimeToLive? TimeToLive { get; private set; }

    /// <summary>
    /// Gets a value indicating whether a step adds to the tally, so the plan writes it.
    /// </summary>
    public bool IsWrite => Sum != Tally.Count;

    /// <summary>
    /// Adds a step's amount, unless the sum would pass <see cref="long.MaxValue"/>.
    /// </summary>
    /// <param name="step">The step.</param>
    /// <returns>True when the amount was added.</returns>
    public bool TryAdd(EtcdTallyStep step)
    {
        if (Sum > long.MaxValue - step.Amount)
        {
            return false;
        }

        if (!IsWrite)
        {
            TimeToLive = step.TimeToLive;
        }

        Sum += step.Amount;
        return true;
    }

    /// <summary>
    /// Takes back a step's amount.
    /// </summary>
    /// <param name="step">The step, which <see cref="TryAdd"/> added.</param>
    public void Remove(EtcdTallyStep step) => Sum -= step.Amount;
}
