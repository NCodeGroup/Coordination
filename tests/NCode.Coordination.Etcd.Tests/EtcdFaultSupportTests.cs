// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Tests;

public sealed class EtcdFaultSupportTests
{
    #region RunThenRepairAsync Tests

    [Fact]
    public async Task RunThenRepairAsync_WhenTheWorkSucceeds_RepairsAndReturnsItsResult()
    {
        const int expected = 7;
        var cancellationToken = TestContext.Current.CancellationToken;
        var repaired = false;

        var result = await EtcdFaultSupport.RunThenRepairAsync(
            _ => ValueTask.FromResult(expected),
            _ =>
            {
                repaired = true;
                return ValueTask.CompletedTask;
            },
            cancellationToken
        );

        Assert.Equal(expected, result);
        Assert.True(repaired);
    }

    [Fact]
    public async Task RunThenRepairAsync_WhenTheWorkFails_RepairsAndRethrowsTheFailure()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var failure = new InvalidOperationException("work");
        var repaired = false;

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            EtcdFaultSupport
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

        Assert.Same(failure, exception);
        Assert.True(repaired);
    }

    [Fact]
    public async Task RunThenRepairAsync_WhenTheRepairFailsAfterAFailure_ThrowsBothWithTheFailureFirst()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var failure = new InvalidOperationException("work");
        var fault = new InvalidOperationException("repair");

        var exception = await Assert.ThrowsAsync<AggregateException>(() =>
            EtcdFaultSupport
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
        var fault = new InvalidOperationException("repair");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            EtcdFaultSupport
                .RunThenRepairAsync(
                    _ => ValueTask.FromResult(0),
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
            EtcdFaultSupport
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
