// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;
using Xunit.Sdk;

namespace NCode.Coordination.Tests.Faults;

// The Consul and etcd test projects compile this one source, as they do the helpers it tests.
public sealed class FaultSupportTests
{
    private const int Expected = 7;

    private const string WorkMessage = "work";

    private const string RepairMessage = "repair";

    private const string DeniedMessage = "denied";

    private const string UnavailableMessage = "unavailable";

    private const string PastTheLimitMessage = "The cluster did not answer within 00:01:00";

    private const int SecondCall = 2;

    private static TimeSpan PastTheLimit { get; } = TimeSpan.FromSeconds(61);

    #region WaitUntilAnsweredAsync Tests

    [Fact]
    public async Task WaitUntilAnsweredAsync_WhenTheCallAnswers_ReturnsItsResult()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var result = await FaultSupport.WaitUntilAnsweredAsync(
            _ => ValueTask.FromResult(Expected),
            cancellationToken
        );

        Assert.Equal(Expected, result);
    }

    [Fact]
    public async Task WaitUntilAnsweredAsync_WhenTheCallFailsOtherThanUnavailable_FailsTheTest()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var denied = new CoordinationException(
            CoordinationErrorCodes.AccessDenied,
            false,
            DeniedMessage
        );

        await Assert.ThrowsAsync<EqualException>(() =>
            FaultSupport
                .WaitUntilAnsweredAsync(
                    _ => ValueTask.FromException<int>(denied),
                    cancellationToken
                )
                .AsTask()
        );
    }

    [Fact]
    public async Task WaitUntilAnsweredAsync_WhenTheCallIsUnavailableOnce_ReturnsTheSecondCallsResult()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var time = new ImmediateClock();
        var unavailable = new CoordinationException(
            CoordinationErrorCodes.Unavailable,
            false,
            UnavailableMessage
        );
        var calls = 0;

        var result = await FaultSupport.WaitUntilAnsweredAsync(
            _ =>
            {
                calls++;
                return calls < SecondCall
                    ? ValueTask.FromException<int>(unavailable)
                    : ValueTask.FromResult(calls);
            },
            time,
            cancellationToken
        );

        Assert.Equal(SecondCall, result);
    }

    [Fact]
    public async Task WaitUntilAnsweredAsync_WhenTheCallIsUnavailablePastTheLimit_FailsTheTest()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var time = new ImmediateClock();
        var unavailable = new CoordinationException(
            CoordinationErrorCodes.Unavailable,
            false,
            UnavailableMessage
        );

        var exception = await Assert.ThrowsAsync<TrueException>(() =>
            FaultSupport
                .WaitUntilAnsweredAsync(
                    _ =>
                    {
                        time.Advance(PastTheLimit);
                        return ValueTask.FromException<int>(unavailable);
                    },
                    time,
                    cancellationToken
                )
                .AsTask()
        );

        Assert.StartsWith(PastTheLimitMessage, exception.Message);
    }

    #endregion

    #region RunThenRepairAsync Tests

    [Fact]
    public async Task RunThenRepairAsync_WhenTheWorkSucceeds_ReturnsItsResult()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var result = await FaultSupport.RunThenRepairAsync(
            _ => ValueTask.FromResult(Expected),
            _ => ValueTask.CompletedTask,
            cancellationToken
        );

        Assert.Equal(Expected, result);
    }

    [Fact]
    public async Task RunThenRepairAsync_WhenTheWorkSucceeds_Repairs()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var repaired = false;

        _ = await FaultSupport.RunThenRepairAsync(
            _ => ValueTask.FromResult(Expected),
            _ =>
            {
                repaired = true;
                return ValueTask.CompletedTask;
            },
            cancellationToken
        );

        Assert.True(repaired);
    }

    [Fact]
    public async Task RunThenRepairAsync_WhenTheWorkFails_RethrowsTheFailure()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var failure = new InvalidOperationException(WorkMessage);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            FaultSupport
                .RunThenRepairAsync(
                    _ => ValueTask.FromException<int>(failure),
                    _ => ValueTask.CompletedTask,
                    cancellationToken
                )
                .AsTask()
        );

        Assert.Same(failure, exception);
    }

    [Fact]
    public async Task RunThenRepairAsync_WhenTheWorkFails_Repairs()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var failure = new InvalidOperationException(WorkMessage);
        var repaired = false;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            FaultSupport
                .RunThenRepairAsync(
                    _ => ValueTask.FromException<int>(failure),
                    _ =>
                    {
                        repaired = true;
                        return ValueTask.CompletedTask;
                    },
                    cancellationToken
                )
                .AsTask()
        );

        Assert.True(repaired);
    }

    [Fact]
    public async Task RunThenRepairAsync_WhenTheRepairFailsAfterAFailure_ThrowsBothWithTheFailureFirst()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var failure = new InvalidOperationException(WorkMessage);
        var fault = new InvalidOperationException(RepairMessage);

        var exception = await Assert.ThrowsAsync<AggregateException>(() =>
            FaultSupport
                .RunThenRepairAsync(
                    _ => ValueTask.FromException<int>(failure),
                    _ => ValueTask.FromException(fault),
                    cancellationToken
                )
                .AsTask()
        );

        Assert.Equal<Exception>([failure, fault], exception.InnerExceptions);
    }

    [Fact]
    public async Task RunThenRepairAsync_WhenTheRepairFailsAfterASuccess_ThrowsTheRepairsFailure()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var fault = new InvalidOperationException(RepairMessage);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            FaultSupport
                .RunThenRepairAsync(
                    _ => ValueTask.FromResult(Expected),
                    _ => ValueTask.FromException(fault),
                    cancellationToken
                )
                .AsTask()
        );

        Assert.Same(fault, exception);
    }

    [Fact]
    public async Task RunThenRepairAsync_WhenTheTokenIsCanceled_RepairsOnATokenOfItsOwn()
    {
        using var source = new CancellationTokenSource();
        await source.CancelAsync();
        var canceledToken = source.Token;
        var repairCanceled = true;

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            FaultSupport
                .RunThenRepairAsync(
                    token =>
                    {
                        var canceled = new OperationCanceledException(token);
                        return ValueTask.FromException<int>(canceled);
                    },
                    token =>
                    {
                        repairCanceled = token.IsCancellationRequested;
                        return ValueTask.CompletedTask;
                    },
                    canceledToken
                )
                .AsTask()
        );

        Assert.False(repairCanceled);
    }

    #endregion

    /// <summary>
    /// A fake clock that stands still and whose timers fire as they are created, so the pauses a test meets take no
    /// time.
    /// </summary>
    private sealed class ImmediateClock : FakeTimeProvider
    {
        /// <inheritdoc />
        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period
        ) => base.CreateTimer(callback, state, TimeSpan.Zero, period);
    }
}
