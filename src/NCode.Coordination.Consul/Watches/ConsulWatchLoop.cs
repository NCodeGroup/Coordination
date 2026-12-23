// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Logging;
using NCode.Coordination.Consul.Server;

namespace NCode.Coordination.Consul.Watches;

/// <summary>
/// The one loop of blocking reads of a key, or of the keys under a prefix, that every watch of it in the provider
/// shares: while a watch that has seen its last answer waits, it reads from the index of that answer, paced by a token
/// bucket, until an answer's index differs, and keeps that answer for every watch to take. A read that fails as
/// unavailable is made again from the same index after a pause, so the loop resumes where it was.
/// </summary>
/// <param name="watches">What the watches of the provider share.</param>
/// <param name="target">The key or prefix that the loop reads, and how its reads ask Consul to answer.</param>
/// <param name="opened">The consistent read of the watch that opened the loop, its first answer.</param>
/// <exception cref="ArgumentNullException">What the watches share or the first answer is null.</exception>
// ADR-1043 rules 2 and 8, and ADR-1059.
internal sealed class ConsulWatchLoop(
    ConsulWatches watches,
    ConsulWatchTarget target,
    ConsulKvRead opened
)
{
    /// <summary>
    /// Gets the pause before a read that failed as unavailable is made again.
    /// </summary>
    public static TimeSpan ResumePause { get; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Gets what the watches of the provider share.
    /// </summary>
    private ConsulWatches Watches { get; } =
        watches ?? throw new ArgumentNullException(nameof(watches));

    /// <summary>
    /// Gets the token bucket that paces the blocking reads.
    /// </summary>
    private ConsulWatchPace Pace { get; } = new(watches.Pauses);

    /// <summary>
    /// Gets the lock that guards the last answer and the step that reads on.
    /// </summary>
    private Lock Gate { get; } = new();

    /// <summary>
    /// Gets the source that cancels the read in flight once the last watch leaves.
    /// </summary>
    /// <remarks>
    /// It is never disposed: it holds no timer and no linked token, so a dispose would free nothing, and the last watch
    /// cancels it after a step may have ended on its own, where a source disposed as the step ended would throw.
    /// </remarks>
    private CancellationTokenSource StopSource { get; } = new();

    /// <summary>
    /// Gets or sets the last answer whose index differed from the one before it.
    /// </summary>
    private ConsulKvRead Latest { get; set; } =
        opened ?? throw new ArgumentNullException(nameof(opened));

    /// <summary>
    /// Gets or sets the count of the answers the loop has kept since its first, which tells a watch whether it has
    /// seen the last one.
    /// </summary>
    private long Generation { get; set; }

    /// <summary>
    /// Gets or sets the count of answers at the last answer whose index was below the one before it, or 0 for none.
    /// </summary>
    private long ResetGeneration { get; set; }

    /// <summary>
    /// Gets or sets the step that reads on, or null before the first.
    /// </summary>
    private Task? Step { get; set; }

    /// <summary>
    /// Gets the seam that sends the requests to Consul.
    /// </summary>
    private ConsulServer Server => Watches.Store.Server;

    /// <summary>
    /// Gets the key or prefix that the loop reads, and how its reads ask Consul to answer.
    /// </summary>
    public ConsulWatchTarget Target { get; } = target;

    /// <summary>
    /// Gets or sets the count of the watches that read the loop, which only the registry of loops changes, under its
    /// lock.
    /// </summary>
    public int Users { get; set; }

    /// <summary>
    /// Gets the last answer, with the count of answers the loop has kept and the count at the last answer whose index
    /// went backwards.
    /// </summary>
    /// <returns>The last answer and the two counts.</returns>
    public (ConsulKvRead Latest, long Generation, long ResetGeneration) Snapshot()
    {
        using var scope = Gate.EnterScope();

        return (Latest, Generation, ResetGeneration);
    }

    /// <summary>
    /// Gets the step that reads on until an answer's index differs from the last answer's: the one in flight, or a new
    /// one when none is, unless the loop has kept an answer that the watch hasn't seen. Every watch that waits on the
    /// loop awaits the same step, so one read serves them all.
    /// </summary>
    /// <param name="seen">The count of the loop's answers that the watch has seen.</param>
    /// <returns>
    /// A completed step when the loop has kept an answer that the watch hasn't seen, so the watch takes it instead of
    /// waiting for the next; else the step, which completes once the loop keeps such an answer, or fails as the read
    /// that ended it failed.
    /// </returns>
    public Task Next(long seen)
    {
        using var scope = Gate.EnterScope();

        // A step that completed after the watch last looked is complete, so a new step would read on from its answer
        // and the watch would wait for the answer after it, missing the one it holds.
        if (Generation != seen)
        {
            return Task.CompletedTask;
        }

        if (Step is null || Step.IsCompleted)
        {
            // The step runs on the thread pool, not on the call of the watch that starts it, which may stop waiting
            // for it while the other watches still do.
            var stop = StopSource.Token;
            Step = Task.Run(() => ReadOnAsync(stop).AsTask(), CancellationToken.None);
        }

        return Step;
    }

    /// <summary>
    /// Cancels the read in flight, once the last watch has left the loop.
    /// </summary>
    /// <remarks>
    /// It cancels synchronously, since the last watch leaves the loop as it is disposed, which can't await. The read
    /// is canceled once the watch has left, though it may still be ending as the call returns.
    /// </remarks>
    public void Stop() => StopSource.Cancel();

    /// <summary>
    /// Makes blocking reads from the last answer's index, once the token bucket holds a read each time, until an
    /// answer's index differs, and makes a read again, after a pause, each time it fails as unavailable.
    /// </summary>
    /// <param name="stop">The token that cancels the reads once the last watch leaves.</param>
    /// <returns>A task that completes once the loop keeps an answer whose index differs.</returns>
    /// <exception cref="OperationCanceledException">The token is canceled.</exception>
    /// <exception cref="CoordinationException">A read failed other than as unavailable.</exception>
    private async ValueTask ReadOnAsync(CancellationToken stop)
    {
        while (true)
        {
            stop.ThrowIfCancellationRequested();
            await Pace.WaitAsync(stop).ConfigureAwait(false);
            var blocking = Target.Read with { WaitIndex = Snapshot().Latest.Index };
            ConsulKvRead found;
            try
            {
                found = await Server.ReadAsync(Target.Path, blocking, stop).ConfigureAwait(false);
            }
            catch (CoordinationException exception)
                when (exception.Code == CoordinationErrorCodes.Unavailable)
            {
                // Consul keeps the state, not its history, so the read made again from the same index misses nothing.
                Watches.Logger.WatchReadFailed(exception);
                await Task.Delay(ResumePause, Watches.Pauses, stop).ConfigureAwait(false);
                continue;
            }

            if (Keep(found))
            {
                return;
            }
        }
    }

    /// <summary>
    /// Keeps an answer whose index differs from the last answer's as the last answer.
    /// </summary>
    /// <param name="found">What a blocking read found.</param>
    /// <returns>True when the loop kept it; false when its index is the last answer's, so nothing changed.</returns>
    private bool Keep(ConsulKvRead found)
    {
        using var scope = Gate.EnterScope();
        var index = Latest.Index;
        if (found.Index == index)
        {
            return false;
        }

        Generation++;
        if (found.Index < index)
        {
            ResetGeneration = Generation;
        }

        Latest = found;

        return true;
    }
}
