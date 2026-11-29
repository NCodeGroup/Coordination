// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;

namespace NCode.Coordination.PostgreSql.Tests.Servers;

public sealed class PgPortsTests
{
    #region StartOnFreePortsAsync Tests

    [Fact]
    public async Task StartOnFreePortsAsync_WhenEveryStartFailsUntilTheLimit_ThrowsAnAggregateOfEveryFailure()
    {
        var time = new FakeTimeProvider();
        var cancellationToken = TestContext.Current.CancellationToken;
        var attempts = 0;
        Func<IReadOnlyList<int>, CancellationToken, ValueTask<string>> start = (_, _) =>
        {
            attempts++;
            time.Advance(PgPorts.StartLimit / 2);
            var failure = new InvalidOperationException($"The port is taken, try {attempts}.");
            return ValueTask.FromException<string>(failure);
        };

        var exception = await Assert.ThrowsAsync<AggregateException>(async () =>
            await PgPorts.StartOnFreePortsAsync(1, start, time, cancellationToken)
        );

        Assert.Equal(2, attempts);
        Assert.Equal(2, exception.InnerExceptions.Count);
    }

    [Fact]
    public async Task StartOnFreePortsAsync_WhenTheStartIsCancelled_DoesNotStartAgain()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        var cancellationToken = cancellation.Token;
        var attempts = 0;
        Func<IReadOnlyList<int>, CancellationToken, ValueTask<string>> start = (_, _) =>
        {
            attempts++;
            cancellation.Cancel();
            var failure = new OperationCanceledException(cancellationToken);
            return ValueTask.FromException<string>(failure);
        };

        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await PgPorts.StartOnFreePortsAsync(1, start, cancellationToken)
        );

        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task StartOnFreePortsAsync_WhenAStartTimesOutWithoutCancellation_StartsAgain()
    {
        const string started = "started";
        var cancellationToken = TestContext.Current.CancellationToken;
        var attempts = 0;
        Func<IReadOnlyList<int>, CancellationToken, ValueTask<string>> start = (_, _) =>
        {
            attempts++;
            var failure = new TaskCanceledException("The Docker request timed out.");
            return attempts == 1
                ? ValueTask.FromException<string>(failure)
                : ValueTask.FromResult(started);
        };

        var result = await PgPorts.StartOnFreePortsAsync(1, start, cancellationToken);

        Assert.Equal(started, result);
        Assert.Equal(2, attempts);
    }

    #endregion

    #region StartAgainAsync Tests

    [Fact]
    public async Task StartAgainAsync_WhenEveryStartFailsUntilTheLimit_ThrowsAnAggregateOfEveryFailure()
    {
        var time = new FakeTimeProvider();
        var cancellationToken = TestContext.Current.CancellationToken;
        var attempts = 0;
        Func<CancellationToken, ValueTask> start = _ =>
        {
            attempts++;
            time.Advance(PgPorts.StartLimit / 2);
            var failure = new InvalidOperationException($"The port is taken, try {attempts}.");
            return ValueTask.FromException(failure);
        };

        var exception = await Assert.ThrowsAsync<AggregateException>(async () =>
            await PgPorts.StartAgainAsync(start, time, cancellationToken)
        );

        Assert.Equal(2, attempts);
        Assert.Equal(2, exception.InnerExceptions.Count);
    }

    [Fact]
    public async Task StartAgainAsync_WhenTheStartIsCancelled_DoesNotStartAgain()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        var cancellationToken = cancellation.Token;
        var attempts = 0;
        Func<CancellationToken, ValueTask> start = _ =>
        {
            attempts++;
            cancellation.Cancel();
            var failure = new OperationCanceledException(cancellationToken);
            return ValueTask.FromException(failure);
        };

        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await PgPorts.StartAgainAsync(start, cancellationToken)
        );

        Assert.Equal(1, attempts);
    }

    #endregion
}
