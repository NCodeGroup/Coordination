// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.ExceptionServices;
using System.Threading.Channels;

namespace NCode.Coordination.Etcd.Watches;

/// <summary>
/// One watch's place in a shared stream: the batches the stream hands it, queued until the watch reads them, and the
/// failure that ended the stream, if one did.
/// </summary>
internal sealed class EtcdWatchSubscriber
{
    /// <summary>
    /// The number of batches a watch may leave unread before the stream lets it go, so a slow reader never holds back
    /// the other readers of the stream.
    /// </summary>
    public const int Capacity = 256;

    /// <summary>
    /// Creates the queue of a watch's batches, which the stream alone writes and the watch alone reads.
    /// </summary>
    /// <returns>The queue.</returns>
    private static Channel<EtcdWatchBatch> CreateQueue()
    {
        var options = new BoundedChannelOptions(Capacity)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait,
        };

        return Channel.CreateBounded<EtcdWatchBatch>(options);
    }

    /// <summary>
    /// The failure that ended the stream, or null; written before the queue completes and read once it has.
    /// </summary>
    private Exception? failure;

    /// <summary>
    /// Gets the queue of the batches the stream handed the watch.
    /// </summary>
    private Channel<EtcdWatchBatch> Queue { get; } = CreateQueue();

    /// <summary>
    /// Gets the reader of the batches the stream handed the watch, which completes once the stream lets the watch go.
    /// </summary>
    public ChannelReader<EtcdWatchBatch> Reader => Queue.Reader;

    /// <summary>
    /// Hands the watch a batch, unless it already holds <see cref="Capacity"/> unread batches.
    /// </summary>
    /// <param name="batch">The batch.</param>
    /// <returns>True when the batch is queued; false when the queue is full or complete.</returns>
    public bool TryDeliver(EtcdWatchBatch batch) => Queue.Writer.TryWrite(batch);

    /// <summary>
    /// Lets the watch go: it reads the batches it holds and then goes on from its own revision on a stream of its own.
    /// </summary>
    public void Release() => Queue.Writer.TryComplete();

    /// <summary>
    /// Ends the watch with the failure that ended the stream, once it has read the batches it holds.
    /// </summary>
    /// <param name="exception">The failure.</param>
    /// <exception cref="ArgumentNullException">The failure is null.</exception>
    public void Fail(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        Volatile.Write(ref failure, exception);
        Queue.Writer.TryComplete();
    }

    /// <summary>
    /// Throws the failure that ended the stream, if one did, once the watch has read every batch.
    /// </summary>
    public void ThrowIfFailed()
    {
        if (Volatile.Read(ref failure) is { } exception)
        {
            ExceptionDispatchInfo.Throw(exception);
        }
    }
}
