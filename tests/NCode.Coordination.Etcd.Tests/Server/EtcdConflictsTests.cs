// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdConflictsTests
{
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
        Assert.Equal(
            TimeSpan.FromMilliseconds(expectedMilliseconds),
            EtcdConflicts.Ceiling(attempts)
        );
    }

    #endregion

    #region RunAsync Tests

    [Fact]
    public async Task RunAsync_FirstAttemptDone_ReturnsItsResultWithoutWaiting()
    {
        var jitter = new RecordingJitter();
        var conflicts = new EtcdConflicts(3, TimeProvider.System, jitter);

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
        var jitter = new RecordingJitter();
        var conflicts = new EtcdConflicts(3, TimeProvider.System, jitter);
        var attempts = 0;

        var result = await conflicts.RunAsync(
            _ =>
            {
                attempts++;
                return ValueTask.FromResult((attempts == 2, 2));
            },
            TestContext.Current.CancellationToken
        );

        Assert.Equal(2, result);
        Assert.Equal(2, attempts);
        Assert.Equal([TimeSpan.FromMilliseconds(10)], jitter.Ceilings);
    }

    [Fact]
    public async Task RunAsync_EveryAttemptConflicts_ThrowsUnavailableWithNothingWritten()
    {
        var jitter = new RecordingJitter();
        var conflicts = new EtcdConflicts(3, TimeProvider.System, jitter);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            conflicts
                .RunAsync(
                    _ => ValueTask.FromResult((false, 0)),
                    TestContext.Current.CancellationToken
                )
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdConflicts.ExhaustedMessage, exception.Message);
        Assert.Equal(
            [TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(20)],
            jitter.Ceilings
        );
    }

    [Fact]
    public async Task RunAsync_NullAttempt_Throws()
    {
        var conflicts = new EtcdConflicts(3, TimeProvider.System, new RecordingJitter());

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            conflicts.RunAsync<int>(null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("attempt", exception.ParamName);
    }

    #endregion

    private sealed class RecordingJitter : IEtcdJitter
    {
        public List<TimeSpan> Ceilings { get; } = [];

        public TimeSpan Next(TimeSpan ceiling)
        {
            Ceilings.Add(ceiling);
            return TimeSpan.Zero;
        }
    }
}
