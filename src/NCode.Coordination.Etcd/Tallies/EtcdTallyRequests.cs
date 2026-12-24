// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Values;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Tallies;

/// <summary>
/// Builds the transactions that read and write tallies and their turns, and reads the tallies from the answers.
/// </summary>
// ADR-1060 rules 2, 5 and 6.
internal static class EtcdTallyRequests
{
    /// <summary>
    /// The message of the failure when etcd answers without a range that the request asked for.
    /// </summary>
    public const string MissingRangeMessage =
        "The etcd server answered the read of counters or sequences without a range it asked for.";

    /// <summary>
    /// Builds the read of tallies.
    /// </summary>
    /// <param name="tallies">The tallies.</param>
    /// <returns>A transaction that only reads: the range of each tally, in order.</returns>
    public static EtcdTxnRequest Read(List<EtcdTally> tallies)
    {
        var operations = new List<EtcdRequestOp>(tallies.Count);
        AddRanges(operations, tallies);

        return new EtcdTxnRequest { Success = operations.ToArray() };
    }

    /// <summary>
    /// Builds the write of a plan, which holds only while every tally that the plan read is unchanged and no other
    /// group may write one, and otherwise reads every tally of the group again.
    /// </summary>
    /// <param name="tallies">The tallies of the group.</param>
    /// <param name="plan">The plan.</param>
    /// <param name="leases">The ID of the lease of each time to live, keyed by its whole seconds.</param>
    /// <param name="turn">
    /// The group's turn, whose keys the write compares and deletes, or null for a write that holds only while no
    /// turn waits.
    /// </param>
    /// <returns>The transaction.</returns>
    public static EtcdTxnRequest Write(
        List<EtcdTally> tallies,
        EtcdTallyPlan plan,
        IReadOnlyDictionary<long, long> leases,
        EtcdTurn? turn
    )
    {
        var compares = new List<EtcdCompare>(tallies.Count * 2);
        var operations = new List<EtcdRequestOp>(tallies.Count * 2);
        foreach (var change in plan.Changes)
        {
            var tally = change.Tally;
            var unchanged =
                tally.Revision == 0
                    ? EtcdCompares.Absent(tally.Name)
                    : EtcdCompares.Unchanged(tally.Name, tally.Revision);
            compares.Add(unchanged);

            if (change.IsWrite)
            {
                var put = PutOf(change, leases);
                var operation = new EtcdRequestOp { RequestPut = put };
                operations.Add(operation);
            }
        }

        if (turn is null)
        {
            foreach (var change in plan.Changes)
            {
                var none = EtcdCompares.NoneIn(change.Tally.TurnsStart, change.Tally.TurnsEnd);
                compares.Add(none);
            }
        }
        else
        {
            foreach (var name in turn.Names)
            {
                var own = EtcdCompares.CreatedAt(name, turn.Revision);
                compares.Add(own);
            }

            AddDeletes(operations, turn.Names);
        }

        var ranges = new List<EtcdRequestOp>(tallies.Count);
        AddRanges(ranges, tallies);

        return new EtcdTxnRequest
        {
            Compare = compares.ToArray(),
            Success = operations.ToArray(),
            Failure = ranges.ToArray(),
        };
    }

    /// <summary>
    /// Builds the request that puts a turn under each tally and reads the turns that wait and the tallies.
    /// </summary>
    /// <param name="tallies">The tallies.</param>
    /// <param name="names">The etcd key of the turn under each tally, in the order of the tallies.</param>
    /// <param name="lease">The ID of the lease that the turn's keys are attached to.</param>
    /// <returns>
    /// A transaction whose answer holds the puts, then the turns of each tally, then each tally, each in the order of
    /// the tallies.
    /// </returns>
    public static EtcdTxnRequest Join(List<EtcdTally> tallies, byte[][] names, long lease)
    {
        var operations = new List<EtcdRequestOp>(tallies.Count * 3);
        var marker = EtcdStates.WriteMarker();
        foreach (var name in names)
        {
            var put = new EtcdPutRequest
            {
                Key = name,
                Value = marker,
                Lease = lease,
            };
            var operation = new EtcdRequestOp { RequestPut = put };
            operations.Add(operation);
        }

        AddTurnRanges(operations, tallies);
        AddRanges(operations, tallies);

        return new EtcdTxnRequest { Success = operations.ToArray() };
    }

    /// <summary>
    /// Builds the request that reads the turns that wait and the tallies.
    /// </summary>
    /// <param name="tallies">The tallies.</param>
    /// <returns>
    /// A transaction that only reads: the turns of each tally, then each tally, each in the order of the tallies.
    /// </returns>
    public static EtcdTxnRequest Look(List<EtcdTally> tallies)
    {
        var operations = new List<EtcdRequestOp>(tallies.Count * 2);
        AddTurnRanges(operations, tallies);
        AddRanges(operations, tallies);

        return new EtcdTxnRequest { Success = operations.ToArray() };
    }

    /// <summary>
    /// Builds the request that deletes a turn's keys.
    /// </summary>
    /// <param name="names">The etcd keys of the turn.</param>
    /// <returns>The transaction, which deletes nothing for a key that is gone.</returns>
    public static EtcdTxnRequest Leave(byte[][] names)
    {
        var operations = new List<EtcdRequestOp>(names.Length);
        AddDeletes(operations, names);

        return new EtcdTxnRequest { Success = operations.ToArray() };
    }

    /// <summary>
    /// Reads tallies from the ranges at the end of an answer.
    /// </summary>
    /// <param name="response">The answer.</param>
    /// <param name="tallies">The tallies, in the order of their ranges, which this method loads.</param>
    /// <exception cref="CoordinationException">
    /// The answer lacks a range, or a value isn't one the provider wrote.
    /// </exception>
    public static void Load(EtcdTxnResponse response, List<EtcdTally> tallies)
    {
        var first = response.Responses.Length - tallies.Count;
        for (var position = 0; position < tallies.Count; position++)
        {
            var range = RangeAt(response, first + position);
            var stored = range.Kvs.Length > 0 ? range.Kvs[0] : null;
            tallies[position].Load(stored);
        }
    }

    /// <summary>
    /// Gets one range of an answer.
    /// </summary>
    /// <param name="response">The answer.</param>
    /// <param name="index">The index of the range among the answer's results.</param>
    /// <returns>The range.</returns>
    /// <exception cref="CoordinationException">
    /// The answer holds no range there, with code <c>unavailable</c> and the outcome known.
    /// </exception>
    public static EtcdRangeResponse RangeAt(EtcdTxnResponse response, int index)
    {
        if (
            index >= 0
            && index < response.Responses.Length
            && response.Responses[index].ResponseRange is { } range
        )
        {
            return range;
        }

        throw new CoordinationException(
            CoordinationErrorCodes.Unavailable,
            outcomeUnknown: false,
            MissingRangeMessage
        );
    }

    /// <summary>
    /// Builds the put of a change.
    /// </summary>
    /// <param name="change">The change.</param>
    /// <param name="leases">The ID of the lease of each time to live, keyed by its whole seconds.</param>
    /// <returns>
    /// The put, which keeps the lease of a tally that exists and attaches one that it creates to the lease of its time
    /// to live, if any.
    /// </returns>
    private static EtcdPutRequest PutOf(
        EtcdTallyChange change,
        IReadOnlyDictionary<long, long> leases
    )
    {
        var lease = 0L;
        if (change is { Tally.Revision: 0, TimeToLive: { } timeToLive })
        {
            var seconds = EtcdLeaseTerm.ToSeconds(timeToLive.Duration);
            lease = leases[seconds];
        }

        return new EtcdPutRequest
        {
            Key = change.Tally.Name,
            Value = EtcdStates.Write(change.Tally.Key, change.Sum),
            Lease = lease,
            IgnoreLease = change.Tally.Revision != 0,
        };
    }

    /// <summary>
    /// Adds the range of each tally.
    /// </summary>
    /// <param name="operations">The operations to add to.</param>
    /// <param name="tallies">The tallies.</param>
    private static void AddRanges(List<EtcdRequestOp> operations, List<EtcdTally> tallies)
    {
        foreach (var tally in tallies)
        {
            var range = new EtcdRangeRequest { Key = tally.Name };
            var operation = new EtcdRequestOp { RequestRange = range };
            operations.Add(operation);
        }
    }

    /// <summary>
    /// Adds the range of the turns that wait under each tally, without their values.
    /// </summary>
    /// <param name="operations">The operations to add to.</param>
    /// <param name="tallies">The tallies.</param>
    private static void AddTurnRanges(List<EtcdRequestOp> operations, List<EtcdTally> tallies)
    {
        foreach (var tally in tallies)
        {
            var range = new EtcdRangeRequest
            {
                Key = tally.TurnsStart,
                RangeEnd = tally.TurnsEnd,
                KeysOnly = true,
            };
            var operation = new EtcdRequestOp { RequestRange = range };
            operations.Add(operation);
        }
    }

    /// <summary>
    /// Adds the delete of each key of a turn.
    /// </summary>
    /// <param name="operations">The operations to add to.</param>
    /// <param name="names">The etcd keys of the turn.</param>
    private static void AddDeletes(List<EtcdRequestOp> operations, byte[][] names)
    {
        foreach (var name in names)
        {
            var delete = new EtcdDeleteRangeRequest { Key = name };
            var operation = new EtcdRequestOp { RequestDeleteRange = delete };
            operations.Add(operation);
        }
    }
}
