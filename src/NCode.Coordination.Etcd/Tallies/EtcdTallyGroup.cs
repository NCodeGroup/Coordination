// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Tallies;

/// <summary>
/// The calls that one transaction applies together, in order, and the tallies that they add to.
/// </summary>
// ADR-1060 rules 1 and 2.
internal sealed class EtcdTallyGroup
{
    /// <summary>
    /// The most operations, and the most compares, of one transaction, by etcd's default.
    /// </summary>
    private const int MaxOperations = 128;

    /// <summary>
    /// The most operations that one transaction takes for one tally: a turn's put and the reads of the turns and of
    /// the tally.
    /// </summary>
    private const int OperationsPerTally = 3;

    /// <summary>
    /// The most tallies that the calls of a group add to.
    /// </summary>
    public const int MaxTallies = MaxOperations / OperationsPerTally;

    /// <summary>
    /// Gets the calls, in the order they apply.
    /// </summary>
    public List<EtcdTallyCall> Calls { get; } = [];

    /// <summary>
    /// Gets the tallies that the calls add to, each once.
    /// </summary>
    public List<EtcdTally> Tallies { get; } = [];

    /// <summary>
    /// Gets a value indicating whether the group has started, so no call joins it.
    /// </summary>
    public bool IsStarted { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the count of every tally is known.
    /// </summary>
    public bool IsKnown
    {
        get
        {
            foreach (var tally in Tallies)
            {
                if (!tally.IsKnown)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>
    /// Determines whether a call fits in the group: its tallies are the group's own, or the group's request stays
    /// within the limits with them.
    /// </summary>
    /// <param name="call">The call, none of whose tallies another group holds.</param>
    /// <param name="maxRequestBytes">The most bytes of keys and values that a request may carry.</param>
    /// <returns>True when the call fits.</returns>
    public bool HasRoomFor(EtcdTallyCall call, long maxRequestBytes)
    {
        var count = Tallies.Count;
        foreach (var tally in call.Tallies)
        {
            if (tally.Group is null)
            {
                count++;
            }
        }

        if (count == Tallies.Count)
        {
            return true;
        }

        if (count > MaxTallies)
        {
            return false;
        }

        var bytes = 0L;
        foreach (var tally in Tallies)
        {
            bytes += tally.RequestBytes;
        }

        foreach (var tally in call.Tallies)
        {
            if (tally.Group is null)
            {
                bytes += tally.RequestBytes;
            }
        }

        return bytes <= maxRequestBytes;
    }

    /// <summary>
    /// Adds a call to the group, which then holds every tally of the call.
    /// </summary>
    /// <param name="call">The call, none of whose tallies another group holds.</param>
    public void Add(EtcdTallyCall call)
    {
        Calls.Add(call);
        foreach (var tally in call.Tallies)
        {
            if (tally.Group is null)
            {
                tally.Group = this;
                Tallies.Add(tally);
            }
        }
    }

    /// <summary>
    /// Closes the group to further calls.
    /// </summary>
    public void Start() => IsStarted = true;

    /// <summary>
    /// Forgets the count of every tally, so the next group reads each before it decides.
    /// </summary>
    public void Forget()
    {
        foreach (var tally in Tallies)
        {
            tally.Forget();
        }
    }
}
