// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Logging;
using NCode.Coordination.Consul.Tests;

namespace NCode.Coordination.Consul.Expiry.Tests;

public sealed class ConsulSweeperTests
{
    private static TimeSpan FirstDelay { get; } = TimeSpan.FromSeconds(2);

    private static TimeSpan Interval { get; } = TimeSpan.FromSeconds(5);

    private static TimeSpan WaitLimit { get; } = TimeSpan.FromSeconds(10);

    private sealed class CountingSweep(Exception? firstFailure)
    {
        private TaskCompletionSource First { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        private TaskCompletionSource Second { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task FirstCall => First.Task;

        public Task SecondCall => Second.Task;

        public ValueTask SweepAsync(CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref _calls);
            if (call == 1)
            {
                First.TrySetResult();
                if (firstFailure is null)
                    return ValueTask.CompletedTask;

                return ValueTask.FromException(firstFailure);
            }

            Second.TrySetResult();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StopFailingSweep
    {
        private TaskCompletionSource Entered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task EnteredTask => Entered.Task;

        public async ValueTask SweepAsync(CancellationToken cancellationToken)
        {
            Entered.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw new InvalidOperationException("stopped");
            }
        }
    }

    private static ValueTask WithSweeperAsync(
        Exception? firstFailure,
        Func<ConsulSweeper, CountingTimeProvider, CountingSweep, CancellationToken, ValueTask> test,
        CancellationToken cancellationToken
    )
    {
        var logger = NullLogger<ConsulSweeper>.Instance;
        return WithSweeperAsync(firstFailure, logger, test, cancellationToken);
    }

    private static async ValueTask WithSweeperAsync(
        Exception? firstFailure,
        ILogger<ConsulSweeper> logger,
        Func<ConsulSweeper, CountingTimeProvider, CountingSweep, CancellationToken, ValueTask> test,
        CancellationToken cancellationToken
    )
    {
        var sweep = new CountingSweep(firstFailure);
        var time = new CountingTimeProvider();

        await using var sweeper = new ConsulSweeper(
            sweep.SweepAsync,
            Interval,
            FirstDelay,
            time,
            logger
        );
        await test(sweeper, time, sweep, cancellationToken);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullSweep_Throws()
    {
        var time = TimeProvider.System;
        var logger = NullLogger<ConsulSweeper>.Instance;

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulSweeper(null!, Interval, FirstDelay, time, logger)
        );

        Assert.Equal("sweep", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullTime_Throws()
    {
        var logger = NullLogger<ConsulSweeper>.Instance;
        ValueTask Sweep(CancellationToken cancellationToken) => ValueTask.CompletedTask;

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulSweeper(Sweep, Interval, FirstDelay, null!, logger)
        );

        Assert.Equal("time", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullLogger_Throws()
    {
        var time = TimeProvider.System;
        ValueTask Sweep(CancellationToken cancellationToken) => ValueTask.CompletedTask;

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulSweeper(Sweep, Interval, FirstDelay, time, null!)
        );

        Assert.Equal("logger", exception.ParamName);
    }

    #endregion

    #region Start Tests

    [Fact]
    public async Task Start_Twice_StartsOneTimer()
    {
        await WithSweeperAsync(
            firstFailure: null,
            (sweeper, time, _, _) =>
            {
                sweeper.Start();
                sweeper.Start();

                Assert.Equal(1, time.Timers);
                return ValueTask.CompletedTask;
            },
            TestContext.Current.CancellationToken
        );
    }

    [Fact]
    public async Task Start_AfterDispose_StartsNoTimer()
    {
        await WithSweeperAsync(
            firstFailure: null,
            async (sweeper, time, _, _) =>
            {
                await sweeper.DisposeAsync();

                sweeper.Start();

                Assert.Equal(0, time.Timers);
            },
            TestContext.Current.CancellationToken
        );
    }

    [Fact]
    public async Task Start_FirstDelayPassed_Sweeps()
    {
        await WithSweeperAsync(
            firstFailure: null,
            async (sweeper, time, sweep, cancellationToken) =>
            {
                sweeper.Start();

                time.Advance(FirstDelay);

                await sweep.FirstCall.WaitAsync(WaitLimit, cancellationToken);
                Assert.Equal(1, sweep.Calls);
            },
            TestContext.Current.CancellationToken
        );
    }

    [Fact]
    public async Task Start_BeforeFirstDelay_DoesNotSweep()
    {
        await WithSweeperAsync(
            firstFailure: null,
            (sweeper, time, sweep, _) =>
            {
                var beforeFirstDelay = TimeSpan.FromSeconds(1);
                sweeper.Start();

                time.Advance(beforeFirstDelay);

                Assert.Equal(0, sweep.Calls);
                return ValueTask.CompletedTask;
            },
            TestContext.Current.CancellationToken
        );
    }

    [Fact]
    public async Task Start_IntervalPassedAfterFirstSweep_SweepsAgain()
    {
        await WithSweeperAsync(
            firstFailure: null,
            async (sweeper, time, sweep, cancellationToken) =>
            {
                sweeper.Start();
                time.Advance(FirstDelay);
                await sweep.FirstCall.WaitAsync(WaitLimit, cancellationToken);

                time.Advance(Interval);

                await sweep.SecondCall.WaitAsync(WaitLimit, cancellationToken);
                Assert.Equal(2, sweep.Calls);
            },
            TestContext.Current.CancellationToken
        );
    }

    [Fact]
    public async Task Start_SweepThrowsCoordinationException_LogsSweepFailedAndSweepsAgain()
    {
        var logger = new FakeLogger<ConsulSweeper>();
        var failure = new CoordinationException(
            CoordinationErrorCodes.Unavailable,
            outcomeUnknown: false,
            "down"
        );
        await WithSweeperAsync(
            failure,
            logger,
            async (sweeper, time, sweep, cancellationToken) =>
            {
                sweeper.Start();
                time.Advance(FirstDelay);
                await sweep.FirstCall.WaitAsync(WaitLimit, cancellationToken);

                time.Advance(Interval);

                await sweep.SecondCall.WaitAsync(WaitLimit, cancellationToken);
                var records = logger.Collector.GetSnapshot();
                var record = Assert.Single(records);
                Assert.Equal(EventIds.SweepFailed, record.Id.Id);
                Assert.Equal(LogLevel.Warning, record.Level);
                Assert.Same(failure, record.Exception);
            },
            TestContext.Current.CancellationToken
        );
    }

    [Fact]
    public async Task Start_SweepThrowsUnexpectedly_LogsSweepFaultedAndSweepsAgain()
    {
        var logger = new FakeLogger<ConsulSweeper>();
        var failure = new InvalidOperationException();
        await WithSweeperAsync(
            failure,
            logger,
            async (sweeper, time, sweep, cancellationToken) =>
            {
                sweeper.Start();
                time.Advance(FirstDelay);
                await sweep.FirstCall.WaitAsync(WaitLimit, cancellationToken);

                time.Advance(Interval);

                await sweep.SecondCall.WaitAsync(WaitLimit, cancellationToken);
                var records = logger.Collector.GetSnapshot();
                var record = Assert.Single(records);
                Assert.Equal(EventIds.SweepFaulted, record.Id.Id);
                Assert.Equal(LogLevel.Error, record.Level);
                Assert.Same(failure, record.Exception);
            },
            TestContext.Current.CancellationToken
        );
    }

    #endregion

    #region Dispose Tests

    [Fact]
    public async Task Dispose_Started_StopsTheLoop()
    {
        await WithSweeperAsync(
            firstFailure: null,
            async (sweeper, time, sweep, cancellationToken) =>
            {
                sweeper.Start();
                time.Advance(FirstDelay);
                await sweep.FirstCall.WaitAsync(WaitLimit, cancellationToken);

                sweeper.Dispose();

                time.Advance(Interval);

                Assert.Equal(1, sweep.Calls);
            },
            TestContext.Current.CancellationToken
        );
    }

    [Fact]
    public async Task Dispose_SweepFailsOnTheStop_EndsTheSweepWithoutALog()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var sweep = new StopFailingSweep();
        var time = new FakeTimeProvider();
        var logger = new FakeLogger<ConsulSweeper>();
        var sweeper = new ConsulSweeper(sweep.SweepAsync, Interval, FirstDelay, time, logger);
        sweeper.Start();
        time.Advance(FirstDelay);
        await sweep.EnteredTask.WaitAsync(WaitLimit, cancellationToken);

        sweeper.Dispose();

        // The synchronous dispose leaves the loop running; a second dispose, the asynchronous one, waits for it to end.
        await sweeper.DisposeAsync().AsTask().WaitAsync(WaitLimit, cancellationToken);
        var records = logger.Collector.GetSnapshot();
        Assert.Empty(records);
    }

    #endregion

    #region DisposeAsync Tests

    [Fact]
    public async Task DisposeAsync_Started_StopsTheLoop()
    {
        await WithSweeperAsync(
            firstFailure: null,
            async (sweeper, time, sweep, cancellationToken) =>
            {
                sweeper.Start();
                time.Advance(FirstDelay);
                await sweep.FirstCall.WaitAsync(WaitLimit, cancellationToken);

                await sweeper.DisposeAsync().AsTask().WaitAsync(WaitLimit, cancellationToken);

                time.Advance(Interval);

                Assert.Equal(1, sweep.Calls);
            },
            TestContext.Current.CancellationToken
        );
    }

    [Fact]
    public async Task DisposeAsync_SweepFailsOnTheStop_CompletesWithoutALog()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var sweep = new StopFailingSweep();
        var time = new FakeTimeProvider();
        var logger = new FakeLogger<ConsulSweeper>();
        var sweeper = new ConsulSweeper(sweep.SweepAsync, Interval, FirstDelay, time, logger);
        sweeper.Start();
        time.Advance(FirstDelay);
        await sweep.EnteredTask.WaitAsync(WaitLimit, cancellationToken);

        await sweeper.DisposeAsync();

        var records = logger.Collector.GetSnapshot();
        Assert.Empty(records);
    }

    #endregion
}
