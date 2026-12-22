// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Watches;

/// <summary>
/// One stream of a range of keys that the watches of the range read together: it hands each batch of its cursor to
/// every watch that joined it, and stops once the last watch leaves, the cursor resyncs or the cursor fails.
/// </summary>
/// <param name="cursor">The cursor of the stream, which the share disposes once it stops.</param>
/// <param name="key">The key that the registry of shares holds the share under.</param>
/// <param name="ended">Takes the share out of the registry, called once, when the share stops.</param>
/// <exception cref="ArgumentNullException">The cursor, the key or the callback is null.</exception>
// ADR-1056.
internal sealed class EtcdWatchShare(
    EtcdWatchCursor cursor,
    string key,
    Action<EtcdWatchShare> ended
)
{
    /// <summary>
    /// Gets the cursor of the stream.
    /// </summary>
    private EtcdWatchCursor Cursor { get; } =
        cursor ?? throw new ArgumentNullException(nameof(cursor));

    /// <summary>
    /// Gets the callback that takes the share out of the registry.
    /// </summary>
    private Action<EtcdWatchShare> Ended { get; } =
        ended ?? throw new ArgumentNullException(nameof(ended));

    /// <summary>
    /// Gets the lock that guards the subscribers and the end of the share.
    /// </summary>
    private Lock Gate { get; } = new();

    /// <summary>
    /// Gets the watches that read the stream.
    /// </summary>
    private List<EtcdWatchSubscriber> Subscribers { get; } = [];

    /// <summary>
    /// Gets the source that stops the stream once the last watch leaves.
    /// </summary>
    /// <remarks>
    /// It is never disposed: it holds no timer and no linked token, so a dispose would free nothing, and the last watch
    /// cancels it after the stream may have ended on its own, where a source disposed as the stream ended would throw.
    /// </remarks>
    private CancellationTokenSource Stop { get; } = new();

    /// <summary>
    /// Gets or sets a value indicating whether the share has stopped, so no watch joins it.
    /// </summary>
    private bool Stopped { get; set; }

    /// <summary>
    /// Gets the key that the registry of shares holds the share under.
    /// </summary>
    public string Key { get; } = key ?? throw new ArgumentNullException(nameof(key));

    /// <summary>
    /// Starts reading the stream, once, after the first watch joined.
    /// </summary>
    public void Start()
    {
        // The pump runs on the thread pool, not on the call of the watch that starts it, which it outlives, and nothing
        // awaits it: it hands any failure to the watches and closes its cursor itself.
        _ = Task.Run(() => PumpAsync(Stop.Token).AsTask(), CancellationToken.None);
    }

    /// <summary>
    /// Joins a watch to the stream when the stream hasn't passed the watch's revision, so the stream still owes every
    /// change at that revision or later.
    /// </summary>
    /// <param name="start">The revision the watch reads from, inclusive.</param>
    /// <returns>The watch's place in the stream, or null when the share stopped or the stream passed the revision.</returns>
    public EtcdWatchSubscriber? TryJoin(long start)
    {
        using var scope = Gate.EnterScope();
        if (Stopped || start < Cursor.Next)
        {
            return null;
        }

        var subscriber = new EtcdWatchSubscriber();
        Subscribers.Add(subscriber);
        return subscriber;
    }

    /// <summary>
    /// Takes a watch out of the stream, and stops the stream when it was the last.
    /// </summary>
    /// <param name="subscriber">The watch's place in the stream.</param>
    /// <returns>
    /// A task that completes once the watch has left, and the stream has been told to stop when it was the last.
    /// </returns>
    /// <exception cref="ArgumentNullException">The watch's place is null.</exception>
    public async ValueTask LeaveAsync(EtcdWatchSubscriber subscriber)
    {
        ArgumentNullException.ThrowIfNull(subscriber);

        // A lock block, so the callback and the stop below run once the lock is released: the callback takes the
        // registry's lock, which the registry holds while it takes this one.
        lock (Gate)
        {
            if (!Subscribers.Remove(subscriber) || Subscribers.Count > 0 || Stopped)
            {
                return;
            }

            Stopped = true;
        }

        Ended(this);
        await Stop.CancelAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Reads the stream until it stops, and hands each batch to every watch.
    /// </summary>
    /// <param name="stop">The token that stops the stream once the last watch leaves.</param>
    /// <returns>A task that completes once the stream has stopped and its cursor is closed.</returns>
    private async ValueTask PumpAsync(CancellationToken stop)
    {
        try
        {
            while (true)
            {
                var batch = await Cursor.NextAsync(stop).ConfigureAwait(false);
                if (!Deliver(batch))
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The last watch left.
        }
        catch (Exception exception)
        {
            Fail(exception);
        }
        finally
        {
            await Cursor.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Hands a batch to every watch, and lets go each watch whose queue is full; a resync ends every watch's place.
    /// </summary>
    /// <param name="batch">The batch.</param>
    /// <returns>True while the share goes on; false once it has stopped.</returns>
    private bool Deliver(EtcdWatchBatch batch)
    {
        // A lock block, so the callback below runs once the lock is released: it takes the registry's lock, which the
        // registry holds while it takes this one.
        lock (Gate)
        {
            if (Stopped)
            {
                return false;
            }

            for (var index = Subscribers.Count - 1; index >= 0; index--)
            {
                var subscriber = Subscribers[index];
                var delivered = subscriber.TryDeliver(batch);
                if (!delivered || batch.IsResync)
                {
                    // A watch let go before it read the resync reads its keys from its own revision and meets the
                    // same compaction on a stream of its own.
                    subscriber.Release();
                    Subscribers.RemoveAt(index);
                }
            }

            if (Subscribers.Count > 0)
            {
                return true;
            }

            Stopped = true;
        }

        Ended(this);
        return false;
    }

    /// <summary>
    /// Ends every watch with the failure that ended the stream.
    /// </summary>
    /// <param name="exception">The failure.</param>
    private void Fail(Exception exception)
    {
        EtcdWatchSubscriber[] failed;

        // A lock block, so the callback and the failures below run once the lock is released: the callback takes the
        // registry's lock, which the registry holds while it takes this one.
        lock (Gate)
        {
            if (Stopped)
            {
                return;
            }

            Stopped = true;
            failed = Subscribers.ToArray();
            Subscribers.Clear();
        }

        Ended(this);
        foreach (var subscriber in failed)
        {
            subscriber.Fail(exception);
        }
    }
}
