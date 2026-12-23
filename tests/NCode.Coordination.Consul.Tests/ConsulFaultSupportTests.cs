// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Xunit.Sdk;

namespace NCode.Coordination.Consul.Tests;

public sealed class ConsulFaultSupportTests
{
    private const int Expected = 7;

    private const int ServerCount = 3;

    private const int FirstServer = 0;

    private const int SecondServer = 1;

    private const int LastServer = ServerCount - 1;

    private const string WorkMessage = "work";

    private const string RepairMessage = "repair";

    private const string DeniedMessage = "denied";

    #region FollowerOf Tests

    [Fact]
    public void FollowerOf_WhenTheLeaderIsNotTheLastServer_ReturnsTheNextServer()
    {
        var follower = ConsulFaultSupport.FollowerOf(FirstServer, ServerCount);

        Assert.Equal(SecondServer, follower);
    }

    [Fact]
    public void FollowerOf_WhenTheLeaderIsTheLastServer_ReturnsTheFirstServer()
    {
        var follower = ConsulFaultSupport.FollowerOf(LastServer, ServerCount);

        Assert.Equal(FirstServer, follower);
    }

    #endregion

    #region WaitUntilAnsweredAsync Tests

    [Fact]
    public async Task WaitUntilAnsweredAsync_WhenTheCallAnswers_ReturnsItsResult()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var result = await ConsulFaultSupport.WaitUntilAnsweredAsync(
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
            ConsulFaultSupport
                .WaitUntilAnsweredAsync(
                    _ => ValueTask.FromException<int>(denied),
                    cancellationToken
                )
                .AsTask()
        );
    }

    #endregion

    #region RunThenRepairAsync Tests

    [Fact]
    public async Task RunThenRepairAsync_WhenTheWorkSucceeds_ReturnsItsResult()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var result = await ConsulFaultSupport.RunThenRepairAsync(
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

        _ = await ConsulFaultSupport.RunThenRepairAsync(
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
            ConsulFaultSupport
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
            ConsulFaultSupport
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
            ConsulFaultSupport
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
            ConsulFaultSupport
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
            ConsulFaultSupport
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
}
