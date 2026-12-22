// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using NCode.Coordination.Consul.Logging;

namespace NCode.Coordination.Consul.Expiry;

/// <summary>
/// Runs the sweep on a timer until it is disposed, and sweeps again after a sweep fails.
/// </summary>
/// <param name="sweep">The sweep to run at each tick.</param>
/// <param name="schedule">The time from the start to the first sweep, and the time between the sweeps.</param>
/// <param name="time">The clock that times the sweeps.</param>
/// <param name="logger">The logger that reports a failed sweep.</param>
/// <exception cref="ArgumentNullException">The sweep, the clock or the logger are null.</exception>
// ADR-1041 rule 7.
internal sealed class ConsulSweeper(
    Func<CancellationToken, ValueTask> sweep,
    ConsulSweepSchedule schedule,
    TimeProvider time,
    ILogger<ConsulSweeper> logger
) : IAsyncDisposable, IDisposable
{
    /// <summary>
    /// Gets the lock that orders starting, cancelling and reading the loop.
    /// </summary>
    private Lock Gate { get; } = new();

    /// <summary>
    /// Gets or sets a value that indicates whether the loop was started.
    /// </summary>
    private bool Started { get; set; }

    /// <summary>
    /// Gets or sets a value that indicates whether the sweeper was cancelled.
    /// </summary>
    private bool Cancelled { get; set; }

    /// <summary>
    /// Gets the source of the token that ends the loop.
    /// </summary>
    private CancellationTokenSource Cancellation { get; } = new();

    /// <summary>
    /// Gets or sets the task of the loop.
    /// </summary>
    private Task Loop { get; set; } = Task.CompletedTask;

    /// <summary>
    /// Gets or sets the timer that ticks the sweeps, which <see cref="Start" /> creates.
    /// </summary>
    private ITimer? Timer { get; set; }

    /// <summary>
    /// Gets the sweep to run at each tick.
    /// </summary>
    private Func<CancellationToken, ValueTask> Sweep { get; } =
        sweep ?? throw new ArgumentNullException(nameof(sweep));

    /// <summary>
    /// Gets the time from the start to the first sweep, and the time between the sweeps.
    /// </summary>
    private ConsulSweepSchedule Schedule { get; } = schedule;

    /// <summary>
    /// Gets the clock that times the sweeps.
    /// </summary>
    private TimeProvider Time { get; } = time ?? throw new ArgumentNullException(nameof(time));

    /// <summary>
    /// Gets the logger that reports a failed sweep.
    /// </summary>
    private ILogger<ConsulSweeper> Logger { get; } =
        logger ?? throw new ArgumentNullException(nameof(logger));

    /// <summary>
    /// Starts the loop that sweeps at each tick of a timer, unless it was already started or disposed.
    /// </summary>
    public void Start()
    {
        using var scope = Gate.EnterScope();
        if (Cancelled || Started)
        {
            return;
        }

        Started = true;
        var options = new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
        };
        var ticks = Channel.CreateBounded<bool>(options);
        var writer = ticks.Writer;
        // The clock's timer ticks the loop, first after the first delay and then once every interval; a PeriodicTimer
        // can't, since its first tick comes a whole interval after its start.
        Timer = Time.CreateTimer(
            _ => writer.TryWrite(true),
            null,
            Schedule.FirstDelay,
            Schedule.Interval
        );
        var reader = ticks.Reader;
        var token = Cancellation.Token;
        Loop = Task.Run(() => RunAsync(reader, token).AsTask(), CancellationToken.None);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        var first = TryBeginDispose(out var timer, out var loop);
        if (first)
        {
            await Cancellation.CancelAsync().ConfigureAwait(false);
        }

        try
        {
            await loop.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The sweeper is stopped, and the loop ended with its cancellation.
        }

        if (first)
        {
            timer?.Dispose();
            Cancellation.Dispose();
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// Cancels the loop without waiting for it to end, so a sweep may still be ending when the call returns; only
    /// <see cref="DisposeAsync"/> waits for the loop.
    /// </remarks>
    public void Dispose()
    {
        if (!TryBeginDispose(out var timer, out _))
        {
            return;
        }

        Cancellation.Cancel();
        timer?.Dispose();
        // The loop's token is already cancelled, and a cancelled token still reads as cancelled once its
        // source is disposed, so the loop's catch ends it quietly.
        Cancellation.Dispose();
    }

    /// <summary>
    /// Tries to begin the dispose: marks the sweeper cancelled, so that it starts no loop, unless an earlier call did,
    /// and reads its timer and loop under the lock either way. The caller cancels the loop's token after the lock, so
    /// no callback of the token runs under it.
    /// </summary>
    /// <param name="timer">The timer, or null when the loop never started.</param>
    /// <param name="loop">The task of the loop.</param>
    /// <returns>
    /// True when this call marked the sweeper cancelled, and so cancels the loop's token and disposes the timer and
    /// the token's source; false when an earlier call did.
    /// </returns>
    private bool TryBeginDispose(out ITimer? timer, out Task loop)
    {
        using var scope = Gate.EnterScope();
        timer = Timer;
        loop = Loop;
        if (Cancelled)
        {
            return false;
        }

        Cancelled = true;
        return true;
    }

    /// <summary>
    /// Sweeps at each tick of the timer, until the token is cancelled.
    /// </summary>
    /// <param name="ticks">The reader of the ticks that the timer writes.</param>
    /// <param name="cancellationToken">The token that ends the loop, which is the sweeper's own.</param>
    /// <returns>A task that completes when the loop ends; its own cancellation ends it quietly.</returns>
    private async ValueTask RunAsync(ChannelReader<bool> ticks, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var _ in ticks.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                await SweepQuietlyAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // The sweeper is stopped; a sweep that the stop interrupted needs no report.
        }
    }

    /// <summary>
    /// Runs one sweep and swallows its failure, unless the sweeper was cancelled.
    /// </summary>
    /// <param name="cancellationToken">The token that ends the loop, which is the sweeper's own.</param>
    /// <returns>A task that completes when the sweep ends, or fails when it was cancelled.</returns>
    private async ValueTask SweepQuietlyAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Sweep(cancellationToken).ConfigureAwait(false);
        }
        catch (CoordinationException exception) when (!cancellationToken.IsCancellationRequested)
        {
            // The next tick sweeps again, and one failed sweep must not end the sweeping.
            Logger.SweepFailed(exception);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // As for a CoordinationException above, but logged as unexpected.
            Logger.SweepFaulted(exception);
        }
    }
}
