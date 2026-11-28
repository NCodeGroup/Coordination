// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Testing;

namespace NCode.Coordination.InProcess.Tests;

/// <summary>
/// Creates the in-process provider as the conformance target of the contract suites, and behind a decorator whose
/// connections a test drops, for the dropped-connection runs.
/// </summary>
internal static class InProcessConformance
{
    /// <summary>
    /// The number of calls that fail after a drop: more than the 18 calls of a run's second half, 3 clients of 12
    /// steps, so the outage outlasts the run and the test's closing calls meet it, as a server's provider can meet a
    /// connection that dropped after the run's last call.
    /// </summary>
    private const int OutageCalls = 19;

    /// <summary>
    /// Gets how far the ticking target's clock moves each time the provider reads it, so the 10,000 writes that fill a
    /// set take at least 50 seconds of the provider's time, as a slow server's fill can.
    /// </summary>
    private static TimeSpan Tick { get; } = TimeSpan.FromMilliseconds(5);

    /// <summary>
    /// Creates an in-process provider on a fake clock, with a way to advance that clock.
    /// </summary>
    /// <param name="cancellationToken">A token that cancels the creation.</param>
    /// <returns>The target of one contract test.</returns>
    public static ValueTask<ConformanceTarget> CreateTargetAsync(
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        var time = InProcessTesting.CreateTime();
        var provider = new InProcessProvider(time);
        var target = new ConformanceTarget(provider) { AdvanceClock = CreateAdvance(time) };

        return ValueTask.FromResult(target);
    }

    /// <summary>
    /// Creates an in-process provider on a fake clock that moves forward each time the provider reads it, with a way to
    /// advance that clock.
    /// </summary>
    /// <param name="cancellationToken">A token that cancels the creation.</param>
    /// <returns>The target of one contract test.</returns>
    public static ValueTask<ConformanceTarget> CreateTickingTargetAsync(
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        var time = InProcessTesting.CreateTime();
        time.AutoAdvanceAmount = Tick;
        var provider = new InProcessProvider(time);
        var target = new ConformanceTarget(provider) { AdvanceClock = CreateAdvance(time) };

        return ValueTask.FromResult(target);
    }

    /// <summary>
    /// Creates an in-process provider on a fake clock behind a <c>DroppingProvider</c>, with a way to advance the
    /// clock and a way to drop the provider's connections.
    /// </summary>
    /// <param name="cancellationToken">A token that cancels the creation.</param>
    /// <returns>The target of one contract test.</returns>
    public static ValueTask<ConformanceTarget> CreateDroppingTargetAsync(
        CancellationToken cancellationToken
    ) => CreateDroppingTargetAsync(OutageCalls, cancellationToken);

    /// <summary>
    /// Creates an in-process provider behind a <c>DroppingProvider</c> whose outage never ends once its connections
    /// drop, so no call after the drop returns.
    /// </summary>
    /// <param name="cancellationToken">A token that cancels the creation.</param>
    /// <returns>The target of one contract test.</returns>
    public static ValueTask<ConformanceTarget> CreateEndlessDroppingTargetAsync(
        CancellationToken cancellationToken
    ) => CreateDroppingTargetAsync(int.MaxValue, cancellationToken);

    /// <summary>
    /// Creates an in-process provider on a fake clock behind a <c>DroppingProvider</c>, with a way to advance the
    /// clock and a way to drop the provider's connections.
    /// </summary>
    /// <param name="outageCalls">The number of calls that fail in one outage.</param>
    /// <param name="cancellationToken">A token that cancels the creation.</param>
    /// <returns>The target of one contract test.</returns>
    private static ValueTask<ConformanceTarget> CreateDroppingTargetAsync(
        int outageCalls,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        var time = InProcessTesting.CreateTime();
        var inner = new InProcessProvider(time);
        var provider = new DroppingProvider(inner, outageCalls);
        var target = new ConformanceTarget(provider)
        {
            AdvanceClock = CreateAdvance(time),
            DropConnections = provider.Connection.DropAsync,
        };

        return ValueTask.FromResult(target);
    }

    /// <summary>
    /// Creates the delegate that advances a fake clock.
    /// </summary>
    /// <param name="time">The fake clock to advance.</param>
    /// <returns>A delegate that advances <paramref name="time" /> by a duration.</returns>
    private static Func<TimeSpan, CancellationToken, ValueTask> CreateAdvance(FakeTimeProvider time)
    {
        return (duration, _) =>
        {
            time.Advance(duration);
            return ValueTask.CompletedTask;
        };
    }
}
