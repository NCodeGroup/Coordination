// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdPollingTests
{
    #region Constructor Tests

    [Fact]
    public void Constructor_NullTime_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new EtcdPolling(null!));

        Assert.Equal("time", exception.ParamName);
    }

    #endregion

    #region UntilAsync Tests

    [Fact]
    public async Task UntilAsync_NullCondition_Throws()
    {
        var time = new FakeTimeProvider();
        var polling = new EtcdPolling(time);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await polling.UntilAsync(null!, TestContext.Current.CancellationToken)
        );

        Assert.Equal("condition", exception.ParamName);
    }

    [Fact]
    public async Task UntilAsync_ConditionFalseThenTrue_WaitsOneIntervalOnTheClock()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var time = new FakeTimeProvider();
        var polling = new EtcdPolling(time);
        var calls = 0;
        var condition = (CancellationToken _) => ValueTask.FromResult(++calls > 1);

        var wait = polling.UntilAsync(condition, cancellationToken).AsTask();

        Assert.False(wait.IsCompleted);
        Assert.Equal(1, calls);

        time.Advance(EtcdPolling.Interval);

        var timeout = TimeSpan.FromSeconds(10);
        await wait.WaitAsync(timeout, cancellationToken);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task UntilAsync_TokenCanceledDuringTheWait_ThrowsTaskCanceledException()
    {
        var time = new FakeTimeProvider();
        var polling = new EtcdPolling(time);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        var condition = (CancellationToken _) => ValueTask.FromResult(false);

        var wait = polling.UntilAsync(condition, source.Token).AsTask();
        await source.CancelAsync();

        await Assert.ThrowsAsync<TaskCanceledException>(() => wait);
    }

    #endregion
}
