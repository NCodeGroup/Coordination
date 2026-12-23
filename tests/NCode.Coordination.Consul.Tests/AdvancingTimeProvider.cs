// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;

namespace NCode.Coordination.Consul.Tests;

/// <summary>
/// A fake clock that moves forward once, as the next timer is created through it, so a test meets a clock that passes
/// a deadline as a timer for it starts.
/// </summary>
/// <param name="start">The instant at which the clock starts.</param>
internal sealed class AdvancingTimeProvider(DateTimeOffset start) : FakeTimeProvider(start)
{
    /// <summary>
    /// Gets or sets how far the clock moves as the next timer is created, or null for no move.
    /// </summary>
    public TimeSpan? AdvanceAtNextTimer { get; set; }

    /// <inheritdoc />
    public override ITimer CreateTimer(
        TimerCallback callback,
        object? state,
        TimeSpan dueTime,
        TimeSpan period
    )
    {
        if (AdvanceAtNextTimer is { } by)
        {
            AdvanceAtNextTimer = null;
            Advance(by);
        }

        return base.CreateTimer(callback, state, dueTime, period);
    }
}
