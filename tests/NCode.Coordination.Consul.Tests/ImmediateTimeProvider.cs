// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using Microsoft.Extensions.Time.Testing;

namespace NCode.Coordination.Consul.Tests;

/// <summary>
/// A fake clock that stands still, whose timers fire as they are created, and that records each timer's due time, so
/// the pauses that a test meets take no time and the test reads how long they were.
/// </summary>
internal sealed class ImmediateTimeProvider : FakeTimeProvider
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
    /// The timer is due at once, so the fake clock fires it without moving.
    /// </remarks>
    public override ITimer CreateTimer(
        TimerCallback callback,
        object? state,
        TimeSpan dueTime,
        TimeSpan period
    )
    {
        Created.Enqueue(dueTime);

        return base.CreateTimer(callback, state, TimeSpan.Zero, period);
    }
}
