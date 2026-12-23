// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Runtime.CompilerServices;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Watches;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Notifications;

/// <summary>
/// The notifications of the Consul provider: a topic is a key that holds the number of its last message and its most
/// recent messages, which a publish writes again in a check-and-set, and a subscription takes the answers of the
/// blocking reads that the provider's subscriptions of its topic share.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <param name="watches">What the watches of the provider share.</param>
/// <exception cref="ArgumentNullException">The store or what the watches share is null.</exception>
// ADR-1005, ADR-1015 rule 6 and ADR-1043 rules 1 to 3, 8 and 9.
internal sealed class ConsulNotificationService(ConsulStore store, ConsulWatches watches)
    : INotificationService
{
    /// <summary>
    /// Gets the message that refuses a payload longer than <see cref="CoordinationLimits.MaxPayloadLength"/> bytes.
    /// </summary>
    public static string PayloadTooLongMessage { get; } =
        string.Create(
            CultureInfo.InvariantCulture,
            $"A payload has at most {CoordinationLimits.MaxPayloadLength:N0} bytes."
        );

    /// <summary>
    /// Gets what the services of the primitives share.
    /// </summary>
    private ConsulStore Store { get; } = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>
    /// Gets what the watches of the provider share.
    /// </summary>
    private ConsulWatches Watches { get; } =
        watches ?? throw new ArgumentNullException(nameof(watches));

    /// <summary>
    /// Gets the seam that sends the requests to Consul.
    /// </summary>
    private ConsulServer Server => Store.Server;

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    private ConsulKeys Keys => Store.Keys;

    /// <summary>
    /// Gets the loop that repeats an attempt that another writer's change stopped.
    /// </summary>
    private ConsulConflicts Conflicts => Store.Conflicts;

    /// <summary>
    /// Gets the most messages that a topic's key keeps.
    /// </summary>
    private int Kept => Server.Settings.MessagesPerTopic;

    /// <inheritdoc />
    /// <remarks>
    /// The operation reads the topic's key consistently, then writes it again with the next number and the message
    /// after the most recent ones it keeps, in a transaction that holds only while the key is as the read found it,
    /// and tries again when another publish changed it. The key is never deleted, so its numbers never start over.
    /// </remarks>
    /// <exception cref="ArgumentException">The payload is longer than the limit.</exception>
    public async ValueTask PublishAsync(
        CoordinationKey topic,
        ReadOnlyMemory<byte> payload,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(topic);

        if (payload.Length > CoordinationLimits.MaxPayloadLength)
        {
            throw new ArgumentException(PayloadTooLongMessage, nameof(payload));
        }

        ConsulCall.Check(options, cancellationToken);

        var message = payload.ToArray();

        await Conflicts
            .RunAsync(token => PublishOnceAsync(topic, message, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The subscription reads the topic's key consistently and resyncs, then takes the answers of the blocking reads
    /// that the provider's subscriptions of the topic share and delivers the kept messages after the last number it
    /// read, in order. It resyncs when the oldest kept message is past the next number, when the topic's number goes
    /// backwards, and when Consul's index does, and then goes on from the topic's number. A read that fails as
    /// unavailable is made again from the same index, which misses nothing that the topic keeps.
    /// </remarks>
    public IAsyncEnumerable<Notification> SubscribeAsync(
        CoordinationKey topic,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(topic);
        ConsulCall.Check(options, cancellationToken);

        return SubscribeCoreAsync(topic, cancellationToken);
    }

    /// <summary>
    /// Makes one attempt to publish a message.
    /// </summary>
    /// <param name="topic">The topic.</param>
    /// <param name="payload">The payload, which the attempt keeps in the topic's key.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the attempt published the message, which ends the attempts.</returns>
    /// <exception cref="CoordinationException">
    /// A request failed, Consul refused the write, or the key's value isn't one the provider wrote.
    /// </exception>
    private async ValueTask<(bool Done, bool Result)> PublishOnceAsync(
        CoordinationKey topic,
        byte[] payload,
        CancellationToken cancellationToken
    )
    {
        var path = Keys.ForKey(topic, ConsulKeys.Topics);
        var stored = await Store.ReadKeyAsync(path, cancellationToken).ConfigureAwait(false);
        var current = ConsulTopic.Read(stored);
        var next = current.Append(payload, Kept);
        var value = next.Write(topic);
        var unchanged = ConsulOperations.Unchanged(path, stored);
        var set = ConsulOperations.Set(path, value, 0);
        ConsulTxnKv[] operations = [unchanged, set];

        var failed = await Store.TransactAsync(operations, cancellationToken).ConfigureAwait(false);

        return (failed == ConsulStore.Applied, true);
    }

    /// <summary>
    /// Streams the notifications of a topic: a resync at the start, then each message after the last number read, in
    /// order, and a resync whenever one may have been missed.
    /// </summary>
    /// <param name="topic">The topic.</param>
    /// <param name="cancellationToken">The token that cancels the stream.</param>
    /// <returns>A stream of notifications.</returns>
    private async IAsyncEnumerable<Notification> SubscribeCoreAsync(
        CoordinationKey topic,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var path = Keys.ForKey(topic, ConsulKeys.Topics);
        using var cursor = Watches.OpenKey(path);
        var opened = await cursor.ReadAsync(cancellationToken).ConfigureAwait(false);
        var next = ConsulTopic.Of(opened).Count;
        var delivered = 0L;

        yield return Notification.Resync(topic, delivered);

        while (true)
        {
            var answer = await cursor.NextAsync(cancellationToken).ConfigureAwait(false);
            var current = ConsulTopic.Of(answer.Read);
            if (answer.Reset || current.Count < next || current.Oldest > next + 1)
            {
                next = current.Count;
                yield return Notification.Resync(topic, delivered);
                continue;
            }

            // The kept messages run from the oldest to the topic's number, so the one after the last number read is at
            // the position of their difference.
            var messages = current.Messages;
            var start = (int)(next + 1 - current.Oldest);
            for (var position = start; position < messages.Length; position++)
            {
                delivered = current.Oldest + position;
                yield return Notification.Message(topic, delivered, messages[position]);
            }

            next = current.Count;
        }
    }
}
