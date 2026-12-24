// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Server;

/// <summary>
/// Repeats an operation that reads, then writes on a condition, while other writers change what it read: at most a set
/// number of attempts, each after a random delay that grows with the attempts so far.
/// </summary>
/// <param name="maxAttempts">The most attempts that the operation makes.</param>
/// <param name="time">The clock that the delays wait on.</param>
/// <param name="jitter">The source of the random delays.</param>
// ADR-1040 rule 4.
internal class ConsulConflicts(int maxAttempts, TimeProvider time, IConsulJitter jitter)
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
    private TimeProvider Time { get; } = time ?? throw new ArgumentNullException(nameof(time));

    /// <summary>
    /// Gets the source of the random delays.
    /// </summary>
    private IConsulJitter Jitter { get; } =
        jitter ?? throw new ArgumentNullException(nameof(jitter));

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
    /// Waits a random time, up to a ceiling.
    /// </summary>
    /// <param name="ceiling">The longest time to wait.</param>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>A task that completes when the wait is over.</returns>
    public async ValueTask PauseAsync(TimeSpan ceiling, CancellationToken cancellationToken)
    {
        var delay = Jitter.Next(ceiling);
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
}
