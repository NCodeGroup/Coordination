// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// Repeats an operation that reads, then writes on a condition, while other writers change what it read: at most a set
/// number of attempts, each after a random delay that grows with the attempts so far.
/// </summary>
/// <param name="maxAttempts">The most attempts that the operation makes.</param>
/// <param name="time">The clock that the delays wait on.</param>
/// <param name="jitter">The source of the random delays.</param>
// ADR-1048 rule 4.
internal class EtcdConflicts(int maxAttempts, TimeProvider time, IEtcdJitter jitter)
{
    /// <summary>
    /// The message of the failure after the last attempt.
    /// </summary>
    public const string ExhaustedMessage =
        "Other writers changed what the operation read before each of its attempts could write, so it wrote nothing.";

    /// <summary>
    /// Gets the ceiling of the delay before the second attempt.
    /// </summary>
    public static TimeSpan FirstCeiling { get; } = TimeSpan.FromMilliseconds(10);

    /// <summary>
    /// Gets the ceiling that the delays never pass.
    /// </summary>
    public static TimeSpan LastCeiling { get; } = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// Gets the most attempts that the operation makes.
    /// </summary>
    public int MaxAttempts { get; } = maxAttempts;

    /// <summary>
    /// Gets the clock that the delays wait on.
    /// </summary>
    private TimeProvider Time { get; } = time;

    /// <summary>
    /// Gets the source of the random delays.
    /// </summary>
    private IEtcdJitter Jitter { get; } = jitter;

    /// <summary>
    /// Gets the ceiling of the random delay that follows a number of attempts.
    /// </summary>
    /// <param name="attempts">The attempts made so far, 1 or more.</param>
    /// <returns>The ceiling, which doubles from 10 milliseconds up to 200.</returns>
    public static TimeSpan Ceiling(int attempts)
    {
        var ceiling = FirstCeiling;
        for (var doubled = 1; doubled < attempts && ceiling < LastCeiling; doubled++)
        {
            ceiling *= 2;
        }

        return ceiling < LastCeiling ? ceiling : LastCeiling;
    }

    /// <summary>
    /// Waits a random time, so that contending writers drift apart.
    /// </summary>
    /// <param name="ceiling">The longest wait, which <see cref="LastCeiling"/> caps.</param>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>A task that completes after the wait.</returns>
    public async ValueTask PauseAsync(TimeSpan ceiling, CancellationToken cancellationToken)
    {
        var capped = ceiling < LastCeiling ? ceiling : LastCeiling;
        var delay = Jitter.Next(capped);

        await Task.Delay(delay, Time, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs an attempt until it is done or the attempts are used up, waiting a random time before each repeat.
    /// </summary>
    /// <typeparam name="T">The type that the attempt returns.</typeparam>
    /// <param name="attempt">The attempt, which returns whether it is done and its result.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The result of the attempt that was done.</returns>
    /// <exception cref="ArgumentNullException">The attempt is null.</exception>
    /// <exception cref="CoordinationException">
    /// Every attempt met a change by another writer, so nothing was written, or an attempt failed.
    /// </exception>
    public async ValueTask<T> RunAsync<T>(
        Func<CancellationToken, ValueTask<(bool Done, T Result)>> attempt,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(attempt);

        for (var attempts = 0; attempts < MaxAttempts; attempts++)
        {
            if (attempts > 0)
            {
                var ceiling = Ceiling(attempts);
                await PauseAsync(ceiling, cancellationToken).ConfigureAwait(false);
            }

            var (done, result) = await attempt(cancellationToken).ConfigureAwait(false);
            if (done)
            {
                return result;
            }
        }

        throw new CoordinationException(
            CoordinationErrorCodes.Unavailable,
            outcomeUnknown: false,
            ExhaustedMessage
        );
    }

    /// <summary>
    /// Runs an attempt that returns only whether it is done until it is done or the attempts are used up, waiting a
    /// random time before each repeat.
    /// </summary>
    /// <param name="attempt">The attempt, which returns whether it is done.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>A task that completes once an attempt is done.</returns>
    /// <exception cref="ArgumentNullException">The attempt is null.</exception>
    /// <exception cref="CoordinationException">
    /// Every attempt met a change by another writer, so nothing was written, or an attempt failed.
    /// </exception>
    public async ValueTask RunAsync(
        Func<CancellationToken, ValueTask<bool>> attempt,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(attempt);

        await RunAsync(
                async token =>
                {
                    var done = await attempt(token).ConfigureAwait(false);
                    return (done, done);
                },
                cancellationToken
            )
            .ConfigureAwait(false);
    }
}
