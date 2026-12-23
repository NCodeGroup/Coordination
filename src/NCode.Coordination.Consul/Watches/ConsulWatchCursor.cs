// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Logging;
using NCode.Coordination.Consul.Server;

namespace NCode.Coordination.Consul.Watches;

/// <summary>
/// The reads of one watch of a key, or of the keys under a prefix: a consistent read, then blocking reads from the
/// index of the last answer, paced by a token bucket, which a deadline on the caller's clock may cut short. A read
/// that fails as unavailable is made again from the same index after a pause, so the watch resumes where it was.
/// </summary>
/// <param name="watches">What the watches of the provider share.</param>
/// <param name="path">The path of the key or of the prefix.</param>
/// <param name="read">How the reads ask Consul to answer: for a prefix, every key that starts with it.</param>
/// <exception cref="ArgumentNullException">What the watches share or the path is null.</exception>
// ADR-1043 rules 2, 4 and 8.
internal sealed class ConsulWatchCursor(ConsulWatches watches, string path, ConsulRead read)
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
    /// Gets the path of the key or of the prefix.
    /// </summary>
    private string Path { get; } = path ?? throw new ArgumentNullException(nameof(path));

    /// <summary>
    /// Gets how the reads ask Consul to answer.
    /// </summary>
    private ConsulRead Read { get; } = read;

    /// <summary>
    /// Gets the token bucket that paces the blocking reads.
    /// </summary>
    private ConsulWatchPace Pace { get; } = new(watches.Pauses);

    /// <summary>
    /// Gets the seam that sends the requests to Consul.
    /// </summary>
    private ConsulServer Server => Watches.Store.Server;

    /// <summary>
    /// Gets the index of the last answer, which the next blocking read waits to pass, or 0 before the first read.
    /// </summary>
    public ulong Index { get; private set; }

    /// <summary>
    /// Reads the key or the prefix consistently, as the watch does when it starts.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the read.</param>
    /// <returns>What the read found, whose index the next blocking read waits to pass.</returns>
    /// <exception cref="CoordinationException">The read failed.</exception>
    public async ValueTask<ConsulKvRead> ReadAsync(CancellationToken cancellationToken)
    {
        var consistent = Read with { Consistent = true };
        var found = await Server
            .ReadAsync(Path, consistent, cancellationToken)
            .ConfigureAwait(false);
        Index = found.Index;

        return found;
    }

    /// <summary>
    /// Reads in blocking reads until an answer's index differs from the last answer's.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the reads.</param>
    /// <returns>The answer.</returns>
    /// <exception cref="OperationCanceledException">The token is canceled.</exception>
    /// <exception cref="CoordinationException">A read failed other than as unavailable.</exception>
    public async ValueTask<ConsulWatchAnswer> NextAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            var found = await ResumeAsync(
                    (blocking, token) => Server.ReadAsync(Path, blocking, token),
                    cancellationToken
                )
                .ConfigureAwait(false);
            if (Accept(found) is { } answer)
            {
                return answer;
            }
        }
    }

    /// <summary>
    /// Reads in blocking reads until an answer's index differs from the last answer's, or a deadline passes on the
    /// caller's clock.
    /// </summary>
    /// <param name="deadline">The deadline, as Unix milliseconds, or 0 for none.</param>
    /// <param name="cancellationToken">The token that cancels the reads.</param>
    /// <returns>The answer, or null when the deadline passed first.</returns>
    /// <exception cref="OperationCanceledException">The token is canceled.</exception>
    /// <exception cref="CoordinationException">A read failed other than as unavailable.</exception>
    public async ValueTask<ConsulWatchAnswer?> NextBeforeAsync(
        ulong deadline,
        CancellationToken cancellationToken
    )
    {
        if (deadline == 0)
        {
            return await NextAsync(cancellationToken).ConfigureAwait(false);
        }

        while (true)
        {
            var found = await ResumeAsync(
                    (blocking, token) =>
                        Watches.Reads.ReadBeforeAsync(Path, blocking, deadline, token),
                    cancellationToken
                )
                .ConfigureAwait(false);
            if (found is null)
            {
                return null;
            }

            if (Accept(found) is { } answer)
            {
                return answer;
            }
        }
    }

    /// <summary>
    /// Makes a blocking read from the last answer's index once the token bucket holds a read, and makes it again,
    /// after a pause, each time it fails as unavailable.
    /// </summary>
    /// <typeparam name="T">What the read returns.</typeparam>
    /// <param name="reading">Makes the blocking read that it is given.</param>
    /// <param name="cancellationToken">The token that cancels the reads.</param>
    /// <returns>What the first read that didn't fail returned.</returns>
    /// <exception cref="OperationCanceledException">The token is canceled.</exception>
    /// <exception cref="CoordinationException">A read failed other than as unavailable.</exception>
    private async ValueTask<T> ResumeAsync<T>(
        Func<ConsulRead, CancellationToken, ValueTask<T>> reading,
        CancellationToken cancellationToken
    )
    {
        while (true)
        {
            await Pace.WaitAsync(cancellationToken).ConfigureAwait(false);
            var blocking = Read with { WaitIndex = Index };
            try
            {
                return await reading(blocking, cancellationToken).ConfigureAwait(false);
            }
            catch (CoordinationException exception)
                when (exception.Code == CoordinationErrorCodes.Unavailable)
            {
                // Consul keeps the state, not its history, so the read made again from the same index misses nothing.
                Watches.Logger.WatchReadFailed(exception);
                await Task.Delay(ResumePause, Watches.Pauses, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Takes an answer whose index differs from the last answer's as the last answer.
    /// </summary>
    /// <param name="found">What a blocking read found.</param>
    /// <returns>The answer, or null when its index is the last answer's, so nothing changed.</returns>
    private ConsulWatchAnswer? Accept(ConsulKvRead found)
    {
        if (found.Index == Index)
        {
            return null;
        }

        var reset = found.Index < Index;
        Index = found.Index;

        return new ConsulWatchAnswer(found, reset);
    }
}
