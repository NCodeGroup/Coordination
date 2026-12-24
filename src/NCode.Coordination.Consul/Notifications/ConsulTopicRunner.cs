// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tallies;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Notifications;

/// <summary>
/// Writes the publishes of a group of calls to topics in one transaction: it reads each topic once, numbers the
/// messages in the order that the calls arrived, and writes each topic with its most recent messages.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <param name="turns">The turns that an instance takes.</param>
/// <exception cref="ArgumentNullException">An argument is null.</exception>
// ADR-1064 rules 1 and 2, on ADR-1043 rules 1 to 3.
internal sealed class ConsulTopicRunner(ConsulStore store, ConsulTurns turns)
    : ConsulTallyRunner<ConsulTopicPublish, bool>(store, turns, ConsulKeys.Topics)
{
    /// <summary>
    /// The most messages, of 4 KiB each, that the topics of one group hold together: with the encoding of their
    /// values, the request's body stays below the 512 KiB that Consul accepts.
    /// </summary>
    public const int MaxMessages = 64;

    /// <summary>
    /// Gets the most topics that one group writes, for the number of messages that a topic keeps.
    /// </summary>
    /// <param name="messagesPerTopic">The number of recent messages that a topic's key holds.</param>
    /// <returns>The most topics of a group, at least one.</returns>
    public static int TopicsPerGroup(int messagesPerTopic)
    {
        var perTopic = Math.Max(1, messagesPerTopic);

        return Math.Max(1, MaxMessages / perTopic);
    }

    /// <inheritdoc />
    protected override async ValueTask<ConsulTallyResult<bool>[]?> TryAsync(
        IReadOnlyList<ConsulTallyCall<ConsulTopicPublish, bool>> calls,
        ConsulTxnKv? turnGuard,
        CancellationToken cancellationToken
    )
    {
        var topics = new Dictionary<string, ConsulTopicState>(calls.Count, StringComparer.Ordinal);
        var order = new List<ConsulTopicState>(calls.Count);
        foreach (var call in calls)
        {
            var publish = call.Input;
            if (!topics.ContainsKey(publish.Path))
            {
                var state = new ConsulTopicState(publish.Topic, publish.Path);
                topics.Add(publish.Path, state);
                order.Add(state);
            }
        }

        var kept = Store.Server.Settings.MessagesPerTopic;
        var operations = new List<ConsulTxnKv>((order.Count * 2) + 1);
        if (turnGuard is not null)
        {
            operations.Add(turnGuard);
        }

        var reads = new Task<ConsulKvEntry?>[order.Count];
        for (var position = 0; position < order.Count; position++)
        {
            reads[position] = Store.ReadKeyAsync(order[position].Path, cancellationToken).AsTask();
        }

        var found = await Task.WhenAll(reads).ConfigureAwait(false);
        for (var position = 0; position < order.Count; position++)
        {
            var state = order[position];
            state.Stored = found[position];
            state.Current = ConsulTopic.Read(state.Stored);
            var check = ConsulOperations.Unchanged(state.Path, state.Stored);
            operations.Add(check);
        }

        var results = new ConsulTallyResult<bool>[calls.Count];
        for (var position = 0; position < calls.Count; position++)
        {
            var publish = calls[position].Input;
            var state = topics[publish.Path];
            state.Current = state.Current.Append(publish.Payload, kept);
            results[position] = new ConsulTallyResult<bool> { Result = true };
        }

        foreach (var state in order)
        {
            var value = state.Current.Write(state.Topic);
            var write = ConsulOperations.Set(state.Path, value, 0);
            operations.Add(write);
        }

        var failed = await Store.TransactAsync(operations, cancellationToken).ConfigureAwait(false);

        return failed == ConsulStore.Applied ? results : null;
    }
}
