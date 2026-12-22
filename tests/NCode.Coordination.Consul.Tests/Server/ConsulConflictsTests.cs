// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Tests.Servers;

namespace NCode.Coordination.Consul.Server.Tests;

public sealed class ConsulConflictsTests
{
    private const int MaxAttempts = ConsulScriptedServers.MaxAttempts;

    private static DateTimeOffset Start { get; } = new(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);

    private static TimeSpan First { get; } = TimeSpan.FromMilliseconds(10);

    private static TimeSpan Second { get; } = TimeSpan.FromMilliseconds(20);

    private static ConsulConflicts CreateConflicts(RecordingJitter jitter, TimeProvider time) =>
        new(MaxAttempts, time, jitter);

    private static ValueTask<(bool Done, int Result)> DoneWith(int result) =>
        ValueTask.FromResult((true, result));

    private static ValueTask<(bool Done, int Result)> Conflict() =>
        ValueTask.FromResult((false, 0));

    #region Constructor Tests

    [Fact]
    public void Constructor_NullTime_Throws()
    {
        var jitter = new RecordingJitter();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulConflicts(MaxAttempts, null!, jitter)
        );

        Assert.Equal("time", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullJitter_Throws()
    {
        var time = new FakeTimeProvider(Start);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulConflicts(MaxAttempts, time, null!)
        );

        Assert.Equal("jitter", exception.ParamName);
    }

    #endregion

    #region MaxAttempts Property Tests

    [Fact]
    public void MaxAttempts_Always_IsTheConstructorsValue()
    {
        var jitter = new RecordingJitter();
        var time = new FakeTimeProvider(Start);

        var conflicts = CreateConflicts(jitter, time);

        Assert.Equal(MaxAttempts, conflicts.MaxAttempts);
    }

    #endregion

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

        var ceiling = ConsulConflicts.Ceiling(attempts);

        Assert.Equal(expected, ceiling);
    }

    #endregion

    #region RunAsync Tests

    [Fact]
    public async Task RunAsync_FirstAttemptDone_ReturnsItsResult()
    {
        var jitter = new RecordingJitter();
        var time = new FakeTimeProvider(Start);
        var conflicts = CreateConflicts(jitter, time);

        var result = await conflicts.RunAsync(
            _ => DoneWith(7),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(7, result);
    }

    [Fact]
    public async Task RunAsync_FirstAttemptDone_DrawsNoDelay()
    {
        var jitter = new RecordingJitter();
        var time = new FakeTimeProvider(Start);
        var conflicts = CreateConflicts(jitter, time);

        await conflicts.RunAsync(_ => DoneWith(7), TestContext.Current.CancellationToken);

        Assert.Empty(jitter.Ceilings);
    }

    [Fact]
    public async Task RunAsync_ConflictThenDone_ReturnsTheSecondResult()
    {
        var jitter = new RecordingJitter();
        var time = new FakeTimeProvider(Start);
        var conflicts = CreateConflicts(jitter, time);
        var attempts = 0;

        var result = await conflicts.RunAsync(
            _ =>
            {
                attempts++;
                return attempts == 2 ? DoneWith(2) : Conflict();
            },
            TestContext.Current.CancellationToken
        );

        Assert.Equal(2, result);
    }

    [Fact]
    public async Task RunAsync_ConflictThenDone_DrawsOneDelayUnderTheFirstCeiling()
    {
        var jitter = new RecordingJitter();
        var time = new FakeTimeProvider(Start);
        var conflicts = CreateConflicts(jitter, time);
        var attempts = 0;

        await conflicts.RunAsync(
            _ =>
            {
                attempts++;
                return attempts == 2 ? DoneWith(2) : Conflict();
            },
            TestContext.Current.CancellationToken
        );

        Assert.Equal([First], jitter.Ceilings);
    }

    [Fact]
    public async Task RunAsync_ConflictThenDone_WaitsTheDelayOnItsClock()
    {
        var delay = TimeSpan.FromMinutes(1);
        var bound = TimeSpan.FromSeconds(30);
        var jitter = new RecordingJitter { Delay = delay };
        var time = new FakeTimeProvider(Start);
        var conflicts = CreateConflicts(jitter, time);
        var attempts = 0;

        var running = conflicts
            .RunAsync(
                _ =>
                {
                    attempts++;
                    return attempts == 2 ? DoneWith(2) : Conflict();
                },
                TestContext.Current.CancellationToken
            )
            .AsTask();
        var attemptsBeforeTheDelay = attempts;
        time.Advance(delay);
        var result = await running.WaitAsync(bound, TestContext.Current.CancellationToken);

        Assert.Equal(1, attemptsBeforeTheDelay);
        Assert.Equal(2, result);
    }

    [Fact]
    public async Task RunAsync_EveryAttemptConflicts_ThrowsUnavailableNotAppliedWithTheExhaustedMessage()
    {
        var jitter = new RecordingJitter();
        var time = new FakeTimeProvider(Start);
        var conflicts = CreateConflicts(jitter, time);
        const string expected =
            "Other writers changed what the operation read before each of its attempts could write, so it wrote nothing.";

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            conflicts.RunAsync(_ => Conflict(), TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(expected, exception.Message);
    }

    [Fact]
    public async Task RunAsync_EveryAttemptConflicts_DrawsADelayBeforeEachRepeat()
    {
        var jitter = new RecordingJitter();
        var time = new FakeTimeProvider(Start);
        var conflicts = CreateConflicts(jitter, time);

        var exception = await Record.ExceptionAsync(() =>
            conflicts.RunAsync(_ => Conflict(), TestContext.Current.CancellationToken).AsTask()
        );

        Assert.IsType<CoordinationException>(exception);
        Assert.Equal([First, Second], jitter.Ceilings);
    }

    [Fact]
    public async Task RunAsync_NullAttempt_Throws()
    {
        var jitter = new RecordingJitter();
        var time = new FakeTimeProvider(Start);
        var conflicts = CreateConflicts(jitter, time);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            conflicts.RunAsync<int>(null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("attempt", exception.ParamName);
    }

    #endregion

    private sealed class RecordingJitter : IConsulJitter
    {
        public List<TimeSpan> Ceilings { get; } = [];

        public TimeSpan Delay { get; init; } = TimeSpan.Zero;

        public TimeSpan Next(TimeSpan ceiling)
        {
            Ceilings.Add(ceiling);
            return Delay;
        }
    }
}
