// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Server;

namespace NCode.Coordination.Consul.Watches;

/// <summary>
/// The reads of one watch of a key, or of the keys under a prefix: a consistent read, then the answers of the one loop
/// of blocking reads that every watch of the key or prefix shares, which the watch takes when its index is above the
/// watch's own or went backwards. A deadline on the caller's clock may cut a wait for an answer short, and the loop's
/// read goes on for the other watches.
/// </summary>
/// <param name="watches">What the watches of the provider share.</param>
/// <param name="path">The path of the key or of the prefix.</param>
/// <param name="read">How the reads ask Consul to answer: for a prefix, every key that starts with it.</param>
/// <exception cref="ArgumentNullException">What the watches share or the path is null.</exception>
// ADR-1043 rules 2, 4 and 8, and ADR-1059.
internal sealed class ConsulWatchCursor(ConsulWatches watches, string path, ConsulRead read)
    : IDisposable
{
    /// <summary>
    /// Gets what the watches of the provider share.
    /// </summary>
    private ConsulWatches Watches { get; } =
        watches ?? throw new ArgumentNullException(nameof(watches));

    /// <summary>
    /// Gets the path of the key or of the prefix.
    /// </summary>
    private string Path { get; } = path ?? throw new ArgumentNullException(nameof(path));

    /// <summary>
    /// Gets how the reads ask Consul to answer.
    /// </summary>
    private ConsulRead Read { get; } = read;

    /// <summary>
    /// Gets the seam that sends the requests to Consul.
    /// </summary>
    private ConsulServer Server => Watches.Store.Server;

    /// <summary>
    /// Gets the clock that the deadlines are measured on.
    /// </summary>
    private TimeProvider Time => Watches.Store.Time;

    /// <summary>
    /// Gets or sets the loop that the watch reads, or null before the first read and after the watch left it.
    /// </summary>
    private ConsulWatchLoop? Loop { get; set; }

    /// <summary>
    /// Gets or sets the count of the loop's answers that the watch has seen.
    /// </summary>
    private long Seen { get; set; }

    /// <summary>
    /// Gets or sets the loop's answer that was past the watch's first read when the watch joined it, which the watch
    /// takes first, or null.
    /// </summary>
    private ConsulKvRead? Ahead { get; set; }

    /// <summary>
    /// Gets the index of the last answer the watch took, or of its first read before it took one, or 0 before the
    /// first read, which the watch's next answer is above unless the loop's index went backwards.
    /// </summary>
    public ulong Index { get; private set; }

    /// <summary>
    /// Reads the key or the prefix consistently, as the watch does when it starts, and joins the loop that reads it.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the read.</param>
    /// <returns>What the read found, whose index the next answer differs from.</returns>
    /// <exception cref="InvalidOperationException">The watch has read already.</exception>
    /// <exception cref="CoordinationException">The read failed.</exception>
    public async ValueTask<ConsulKvRead> ReadAsync(CancellationToken cancellationToken)
    {
        if (Loop is not null)
        {
            throw new InvalidOperationException("The watch has read its key already.");
        }

        var consistent = Read with { Consistent = true };
        var found = await Server
            .ReadAsync(Path, consistent, cancellationToken)
            .ConfigureAwait(false);
        Index = found.Index;

        var loop = Watches.Join(Path, Read, found);
        var (latest, generation, _) = loop.Snapshot();
        Loop = loop;
        Seen = generation;
        Ahead = latest.Index > found.Index ? latest : null;

        return found;
    }

    /// <summary>
    /// Waits for the loop's next answer that the watch takes: one whose index is above the watch's own or went
    /// backwards.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>The answer.</returns>
    /// <exception cref="InvalidOperationException">The watch hasn't read, or has left its loop.</exception>
    /// <exception cref="OperationCanceledException">The token is canceled.</exception>
    /// <exception cref="CoordinationException">A read failed other than as unavailable.</exception>
    public async ValueTask<ConsulWatchAnswer> NextAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var loop = JoinedLoop();
        while (true)
        {
            if (Take(loop) is { } answer)
            {
                return answer;
            }

            var step = loop.Next(Seen);
            await step.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Waits for the loop's next answer that the watch takes, as <see cref="NextAsync"/> does, until a deadline passes
    /// on the caller's clock.
    /// </summary>
    /// <param name="deadline">The deadline, as Unix milliseconds, or 0 for none.</param>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>The answer, or null when the deadline passed, or the longest timer of a read ended, first.</returns>
    /// <exception cref="InvalidOperationException">The watch hasn't read, or has left its loop.</exception>
    /// <exception cref="OperationCanceledException">The token is canceled.</exception>
    /// <exception cref="CoordinationException">A read failed other than as unavailable.</exception>
    public async ValueTask<ConsulWatchAnswer?> NextBeforeAsync(
        ulong deadline,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (deadline == 0)
        {
            return await NextAsync(cancellationToken).ConfigureAwait(false);
        }

        var loop = JoinedLoop();

        // The timer starts before the wait, so a clock that moves while the watch waits always ends it. For a deadline
        // too far away for one timer, it ends sooner, and the watch reads again as if the deadline had passed.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var now = ConsulDeadline.Now(Time);
        var left = Math.Clamp((long)deadline - now, 0L, ConsulTimedRead.LongestTimerMilliseconds);
        var remaining = TimeSpan.FromMilliseconds(left);
        var timer = Task.Delay(remaining, Time, stop.Token);
        try
        {
            while (true)
            {
                if (Take(loop) is { } answer)
                {
                    return answer;
                }

                // A clock that moved past the deadline as the timer started leaves the timer behind it, so it never
                // ends.
                var current = ConsulDeadline.Now(Time);
                if (ConsulDeadline.IsPast(deadline, current))
                {
                    return null;
                }

                var step = loop.Next(Seen);
                var first = await Task.WhenAny(timer, step).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (first == timer)
                {
                    return null;
                }

                await step.ConfigureAwait(false);
            }
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Leaves the loop that the watch reads, which stops once its last watch leaves.
    /// </summary>
    public void Dispose()
    {
        if (Loop is not { } loop)
        {
            return;
        }

        Loop = null;
        Watches.Leave(loop);
    }

    /// <summary>
    /// Gets the loop that the watch reads.
    /// </summary>
    /// <returns>The loop.</returns>
    /// <exception cref="InvalidOperationException">The watch hasn't read, or has left its loop.</exception>
    private ConsulWatchLoop JoinedLoop() =>
        Loop
        ?? throw new InvalidOperationException(
            "The watch reads no loop: it hasn't read, or has left it."
        );

    /// <summary>
    /// Takes the loop's answer that the watch hasn't seen, when its index differs from the last answer the watch took:
    /// an answer whose index went backwards in the loop, or one past the watch's index.
    /// </summary>
    /// <param name="loop">The loop that the watch reads.</param>
    /// <returns>The answer, or null when the loop holds none that the watch takes.</returns>
    private ConsulWatchAnswer? Take(ConsulWatchLoop loop)
    {
        if (Ahead is { } ahead)
        {
            Ahead = null;
            Index = ahead.Index;
            return new ConsulWatchAnswer(ahead, false);
        }

        var (latest, generation, resetGeneration) = loop.Snapshot();
        if (generation == Seen)
        {
            return null;
        }

        // An answer at or below the watch's own index came before the watch's own read, unless the loop's index went
        // backwards since the watch last looked, as after Consul restores a snapshot.
        var reset = resetGeneration > Seen;
        Seen = generation;
        if (!reset && latest.Index <= Index)
        {
            return null;
        }

        Index = latest.Index;
        return new ConsulWatchAnswer(latest, reset);
    }
}
