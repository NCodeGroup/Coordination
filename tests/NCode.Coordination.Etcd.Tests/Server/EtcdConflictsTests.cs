// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Etcd.Tests.Servers;

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdConflictsTests
{
    private static DateTimeOffset Start { get; } = new(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);

    #region Ceiling Tests

    [Theory]
    [InlineData(1, 10)]
    [InlineData(2, 20)]
    [InlineData(5, 160)]
    [InlineData(6, 200)]
    [InlineData(99, 200)]
    public void Ceiling_AttemptsSoFar_DoublesFrom10MillisecondsUpTo200(
        int attempts,
        int expectedMilliseconds
    )
    {
        var expected = TimeSpan.FromMilliseconds(expectedMilliseconds);

        var ceiling = EtcdConflicts.Ceiling(attempts);

        Assert.Equal(expected, ceiling);
    }

    #endregion

    #region PauseAsync Tests

    [Theory]
    [InlineData(3, 3)]
    [InlineData(200, 200)]
    [InlineData(201, 200)]
    public async Task PauseAsync_Ceiling_DrawsADelayUpToItAndToTheLastCeiling(
        int ceilingMilliseconds,
        int expectedMilliseconds
    )
    {
        var jitter = new EtcdRecordingJitter();
        var time = new FakeTimeProvider(Start);
        var conflicts = new EtcdConflicts(1, time, jitter);
        var ceiling = TimeSpan.FromMilliseconds(ceilingMilliseconds);
        var expected = TimeSpan.FromMilliseconds(expectedMilliseconds);

        await conflicts.PauseAsync(ceiling, TestContext.Current.CancellationToken);

        Assert.Equal([expected], jitter.Ceilings);
    }

    #endregion

    #region RunAsync Tests

    [Fact]
    public async Task RunAsync_FirstAttemptDone_ReturnsItsResultWithoutWaiting()
    {
        var jitter = new EtcdRecordingJitter();
        var time = new FakeTimeProvider(Start);
        var conflicts = new EtcdConflicts(3, time, jitter);

        var result = await conflicts.RunAsync(
            _ => ValueTask.FromResult((true, 7)),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(7, result);
        Assert.Empty(jitter.Ceilings);
    }

    [Fact]
    public async Task RunAsync_ConflictThenDone_WaitsOnceAndReturnsTheResult()
    {
        var jitter = new EtcdRecordingJitter();
        var time = new FakeTimeProvider(Start);
        var conflicts = new EtcdConflicts(3, time, jitter);
        var attempts = 0;

        var result = await conflicts.RunAsync(
            _ =>
            {
                attempts++;
                return ValueTask.FromResult((attempts == 2, 2));
            },
            TestContext.Current.CancellationToken
        );
        var first = TimeSpan.FromMilliseconds(10);

        Assert.Equal(2, result);
        Assert.Equal(2, attempts);
        Assert.Equal([first], jitter.Ceilings);
    }

    [Fact]
    public async Task RunAsync_ConflictThenDone_WaitsTheDelayOnItsClock()
    {
        var delay = TimeSpan.FromMinutes(1);
        var bound = TimeSpan.FromSeconds(30);
        var jitter = new EtcdRecordingJitter { Delay = delay };
        var time = new FakeTimeProvider(Start);
        var conflicts = new EtcdConflicts(3, time, jitter);
        var attempts = 0;

        var running = conflicts
            .RunAsync(
                _ =>
                {
                    attempts++;
                    return ValueTask.FromResult((attempts == 2, 2));
                },
                TestContext.Current.CancellationToken
            )
            .AsTask();
        var doneBeforeTheDelay = running.IsCompleted;
        var attemptsBeforeTheDelay = attempts;
        time.Advance(delay);
        var result = await running.WaitAsync(bound, TestContext.Current.CancellationToken);

        Assert.False(doneBeforeTheDelay);
        Assert.Equal(1, attemptsBeforeTheDelay);
        Assert.Equal(2, result);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task RunAsync_EveryAttemptConflicts_ThrowsUnavailableWithNothingWritten()
    {
        var jitter = new EtcdRecordingJitter();
        var time = new FakeTimeProvider(Start);
        var conflicts = new EtcdConflicts(3, time, jitter);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            conflicts
                .RunAsync(
                    _ => ValueTask.FromResult((false, 0)),
                    TestContext.Current.CancellationToken
                )
                .AsTask()
        );
        var first = TimeSpan.FromMilliseconds(10);
        var second = TimeSpan.FromMilliseconds(20);

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdConflicts.ExhaustedMessage, exception.Message);
        Assert.Equal([first, second], jitter.Ceilings);
    }

    [Fact]
    public async Task RunAsync_NullAttempt_Throws()
    {
        var jitter = new EtcdRecordingJitter();
        var time = new FakeTimeProvider(Start);
        var conflicts = new EtcdConflicts(3, time, jitter);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            conflicts.RunAsync<int>(null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("attempt", exception.ParamName);
    }

    [Fact]
    public async Task RunAsync_AnAttemptWithoutAResultConflictsThenIsDone_WaitsOnceAndRunsItAgain()
    {
        var jitter = new EtcdRecordingJitter();
        var time = new FakeTimeProvider(Start);
        var conflicts = new EtcdConflicts(3, time, jitter);
        var attempts = 0;

        await conflicts.RunAsync(
            _ =>
            {
                attempts++;
                return ValueTask.FromResult(attempts == 2);
            },
            TestContext.Current.CancellationToken
        );
        var first = TimeSpan.FromMilliseconds(10);

        Assert.Equal(2, attempts);
        Assert.Equal([first], jitter.Ceilings);
    }

    [Fact]
    public async Task RunAsync_NullAttemptWithoutAResult_Throws()
    {
        var jitter = new EtcdRecordingJitter();
        var time = new FakeTimeProvider(Start);
        var conflicts = new EtcdConflicts(3, time, jitter);
        Func<CancellationToken, ValueTask<bool>> attempt = null!;

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            conflicts.RunAsync(attempt, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("attempt", exception.ParamName);
    }

    #endregion
}
