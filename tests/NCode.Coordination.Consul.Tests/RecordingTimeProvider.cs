// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using Microsoft.Extensions.Time.Testing;

namespace NCode.Coordination.Consul.Tests;

/// <summary>
/// A fake clock that records the due time of each timer created through it, so a test reads how long the waits it
/// meets were.
/// </summary>
internal class RecordingTimeProvider : FakeTimeProvider
{
    /// <summary>
    /// Gets the due time of each timer created through this clock, in the order they were created.
    /// </summary>
    private ConcurrentQueue<TimeSpan> Created { get; } = new();

    /// <summary>
    /// Gets a copy of the due time of each timer created through this clock, in the order they were created.
    /// </summary>
    public IReadOnlyList<TimeSpan> DueTimes => [.. Created];

    /// <inheritdoc />
    /// <remarks>
    /// The clock records the due time the timer is created with, and fires the timer after the due time that
    /// <see cref="FireAfter"/> returns for it.
    /// </remarks>
    public override ITimer CreateTimer(
        TimerCallback callback,
        object? state,
        TimeSpan dueTime,
        TimeSpan period
    )
    {
        Created.Enqueue(dueTime);
        var fired = FireAfter(dueTime);

        return base.CreateTimer(callback, state, fired, period);
    }

    /// <summary>
    /// Returns the due time after which the fake clock fires a timer.
    /// </summary>
    /// <param name="dueTime">The due time the timer is created with.</param>
    /// <returns>
    /// The due time after which the fake clock fires the timer, which is the timer's own due time unless an override
    /// changes it.
    /// </returns>
    protected virtual TimeSpan FireAfter(TimeSpan dueTime) => dueTime;
}
