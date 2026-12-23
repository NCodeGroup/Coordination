// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;

namespace NCode.Coordination.Consul.Tests;

/// <summary>
/// A clock that stands still at one instant, whose timers fire at once, on the thread pool, and that records each
/// timer's due time, so the pauses that a test meets take no time and the test reads how long they were.
/// </summary>
internal sealed class ImmediateTimeProvider : TimeProvider
{
    /// <summary>
    /// Gets the instant at which the clock stands.
    /// </summary>
    public static DateTimeOffset Instant { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Gets the due time of each timer created through this clock, in the order they were created.
    /// </summary>
    private ConcurrentQueue<TimeSpan> Created { get; } = new();

    /// <summary>
    /// Gets a copy of the due time of each timer created through this clock, in the order they were created.
    /// </summary>
    public IReadOnlyList<TimeSpan> DueTimes => [.. Created];

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => Instant;

    /// <inheritdoc />
    public override ITimer CreateTimer(
        TimerCallback callback,
        object? state,
        TimeSpan dueTime,
        TimeSpan period
    )
    {
        Created.Enqueue(dueTime);
        ThreadPool.QueueUserWorkItem(_ => callback(state));

        return new FiredTimer();
    }

    /// <summary>
    /// A timer that has fired, which nothing changes or stops.
    /// </summary>
    private sealed class FiredTimer : ITimer
    {
        /// <inheritdoc />
        public bool Change(TimeSpan dueTime, TimeSpan period) => false;

        /// <inheritdoc />
        public void Dispose() { }

        /// <inheritdoc />
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
