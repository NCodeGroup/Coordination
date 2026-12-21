// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.CompilerServices;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Records;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Values;
using NCode.Coordination.Etcd.Watches;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Notifications;

/// <summary>
/// The notifications of the etcd provider: a topic is a key that holds its last message's payload, and the key's
/// version, which each put raises by one, numbers its messages.
/// </summary>
/// <param name="server">The seam to etcd.</param>
/// <param name="keys">The key encoding under the provider's prefix.</param>
/// <param name="watches">The watches that subscriptions read.</param>
/// <exception cref="ArgumentNullException">The server, the keys or the watches is null.</exception>
// ADR-1015 rule 6 and ADR-1051 rules 1 and 3.
internal sealed class EtcdNotificationService(EtcdServer server, EtcdKeys keys, EtcdWatches watches)
    : INotificationService
{
    /// <summary>
    /// The message that refuses a payload longer than <see cref="CoordinationLimits.MaxPayloadLength"/> bytes.
    /// </summary>
    public const string PayloadTooLongMessage = "A payload has at most 4096 bytes.";

    /// <summary>
    /// Gets the seam to etcd.
    /// </summary>
    private EtcdServer Server { get; } = server ?? throw new ArgumentNullException(nameof(server));

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    private EtcdKeys Keys { get; } = keys ?? throw new ArgumentNullException(nameof(keys));

    /// <summary>
    /// Gets the watches that subscriptions read.
    /// </summary>
    private EtcdWatches Watches { get; } =
        watches ?? throw new ArgumentNullException(nameof(watches));

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one put of the topic's key, which holds the payload; etcd raises the key's version by one,
    /// which numbers the message. The key is never deleted, since a key put again starts its version at 1.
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

        EtcdCall.Check(options, cancellationToken);

        var name = Keys.ForKey(topic, EtcdKeys.Topics);
        var segments = EtcdStates.SegmentsOf(topic);
        var data = payload.ToArray();
        var state = new EtcdState
        {
            Version = EtcdStates.CurrentVersion,
            Key = segments,
            Data = data,
        };
        var value = EtcdStates.Serialize(state);
        var request = new EtcdPutRequest { Key = name, Value = value };

        await Server.PutAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The subscription reads the topic's key, then watches it from the read's revision: a put whose version follows
    /// the last one is the next message, and one that skips a version is a gap, which a resync announces before the
    /// message. When etcd compacted the revision the watch would resume from, the subscription reads the key again and
    /// resyncs.
    /// </remarks>
    public IAsyncEnumerable<Notification> SubscribeAsync(
        CoordinationKey topic,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(topic);
        EtcdCall.Check(options, cancellationToken);

        return SubscribeCoreAsync(topic, cancellationToken);
    }

    /// <summary>
    /// Streams the notifications of a topic: a resync at the start, after a gap and after a compaction, then each
    /// message in order.
    /// </summary>
    /// <param name="topic">The topic to stream.</param>
    /// <param name="cancellationToken">The token that cancels the stream.</param>
    /// <returns>A stream of notifications.</returns>
    private async IAsyncEnumerable<Notification> SubscribeCoreAsync(
        CoordinationKey topic,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var name = Keys.ForKey(topic, EtcdKeys.Topics);
        var range = new EtcdWatchRange(name, null);
        var delivered = 0L;

        while (true)
        {
            var read = await Watches
                .ReadAsync(range, false, cancellationToken)
                .ConfigureAwait(false);
            var revision = EtcdRecordRequests.RevisionOf(read.Header, false);
            var cursor = read.Kvs is [var current] ? current.Version : 0;

            yield return Notification.Resync(topic, delivered);

            var changes = Watches.WatchAsync(range, revision.Value + 1, cancellationToken);
            await foreach (var batch in changes.ConfigureAwait(false))
            {
                if (batch.IsCompacted)
                {
                    break;
                }

                foreach (var change in batch.Events)
                {
                    if (
                        change.IsDelete
                        || change.Kv is not { } written
                        || written.Version <= cursor
                    )
                    {
                        continue;
                    }

                    if (written.Version != cursor + 1)
                    {
                        yield return Notification.Resync(topic, delivered);
                    }

                    var state = EtcdStates.Read(written.Value);
                    var payload = EtcdStates.ReadPayload(state);
                    cursor = written.Version;
                    delivered = written.Version;
                    yield return Notification.Message(topic, written.Version, payload);
                }
            }
        }
    }
}
