// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Runtime.CompilerServices;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tallies;
using NCode.Coordination.Consul.Watches;

namespace NCode.Coordination.Consul.Notifications;

/// <summary>
/// The notifications of the Consul provider: a topic is a key that holds the number of its last message and its most
/// recent messages, which the publishes that share a transaction write again in a check-and-set,
/// and a subscription takes the answers of the
/// blocking reads that the provider's subscriptions of its topic share.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <param name="watches">What the watches of the provider share.</param>
/// <param name="tallies">The front end that groups the publishes of the provider's calls.</param>
/// <exception cref="ArgumentNullException">An argument is null.</exception>
// ADR-1005, ADR-1015 rule 6, ADR-1043 rules 1 to 3, 8 and 9, and ADR-1064 rule 1.
internal class ConsulNotificationService(
    ConsulStore store,
    ConsulWatches watches,
    ConsulTallies<ConsulTopicPublish, bool> tallies
) : INotificationService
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
    /// Gets the front end that groups the publishes of the provider's calls.
    /// </summary>
    private ConsulTallies<ConsulTopicPublish, bool> Tallies { get; } =
        tallies ?? throw new ArgumentNullException(nameof(tallies));

    /// <summary>
    /// Gets the most messages that a topic's key keeps.
    /// </summary>
    private int Kept => Server.Settings.MessagesPerTopic;

    /// <inheritdoc />
    /// <remarks>
    /// The operation shares a transaction with the publishes of this provider to the topic at the same time: it reads
    /// the topic's key consistently, then writes it again with the next numbers and the messages after the most recent
    /// ones it keeps, in a transaction that holds only while the key is as the read found it, and tries again when
    /// another publish changed it. The key is never deleted, so its numbers never start over.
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

        var path = Keys.ForKey(topic, ConsulKeys.Topics);
        var bytes = payload.ToArray();
        var publish = new ConsulTopicPublish(topic, path, bytes);
        ConsulTallyTarget[] targets = [new ConsulTallyTarget(topic, path)];

        await Tallies.AddAsync(publish, targets, cancellationToken).ConfigureAwait(false);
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
