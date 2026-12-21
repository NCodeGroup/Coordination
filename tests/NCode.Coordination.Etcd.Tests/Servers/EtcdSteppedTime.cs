// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Threading.Channels;
using Microsoft.Extensions.Time.Testing;

namespace NCode.Coordination.Etcd.Tests.Servers;

/// <summary>
/// A fake clock that a test moves only once the code under test waits on it, so a loop that waits between two reads
/// of etcd makes one more read for each step the test takes.
/// </summary>
internal sealed class EtcdSteppedTime() : FakeTimeProvider(Origin)
{
    private static DateTimeOffset Origin { get; } = new(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Gets the timers that the clock created and that no step has moved the clock for yet.
    /// </summary>
    private Channel<ITimer> Timers { get; } = Channel.CreateUnbounded<ITimer>();

    /// <inheritdoc />
    public override ITimer CreateTimer(
        TimerCallback callback,
        object? state,
        TimeSpan dueTime,
        TimeSpan period
    )
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        Timers.Writer.TryWrite(timer);

        return timer;
    }

    /// <summary>
    /// Waits until the code under test has created a timer that no earlier step moved the clock for, then moves the
    /// clock.
    /// </summary>
    /// <param name="delta">The time to move the clock by.</param>
    /// <param name="cancellationToken">The token that stops the wait.</param>
    /// <returns>A task that completes once the clock has moved.</returns>
    public async ValueTask StepAsync(TimeSpan delta, CancellationToken cancellationToken)
    {
        await Timers.Reader.ReadAsync(cancellationToken);
        Advance(delta);
    }
}
