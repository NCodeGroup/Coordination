// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;

namespace NCode.Coordination.Consul.Watches.Tests;

public sealed class ConsulWatchPaceTests
{
    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static TimeSpan Refill { get; } = TimeSpan.FromMilliseconds(250);

    private static TimeSpan Tick { get; } = TimeSpan.FromTicks(1);

    private FakeTimeProvider Time { get; } = new(Start);

    private async ValueTask<ConsulWatchPace> SpendTheBurstAsync(CancellationToken cancellationToken)
    {
        var pace = new ConsulWatchPace(Time);
        await pace.WaitAsync(cancellationToken);
        await pace.WaitAsync(cancellationToken);

        return pace;
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullTime_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new ConsulWatchPace(null!));

        Assert.Equal("time", exception.ParamName);
    }

    #endregion

    #region Burst Property Tests

    [Fact]
    public void Burst_Always_IsTwo()
    {
        Assert.Equal(2, ConsulWatchPace.Burst);
    }

    #endregion

    #region Refill Property Tests

    [Fact]
    public void Refill_Always_IsAQuarterOfASecond()
    {
        Assert.Equal(Refill, ConsulWatchPace.Refill);
    }

    #endregion

    #region WaitAsync Tests

    [Fact]
    public void WaitAsync_FirstRead_CompletesAtOnce()
    {
        var pace = new ConsulWatchPace(Time);

        var waiting = pace.WaitAsync(TestContext.Current.CancellationToken).AsTask();

        Assert.True(waiting.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task WaitAsync_SecondReadOfTheBurst_CompletesAtOnce()
    {
        var pace = new ConsulWatchPace(Time);
        await pace.WaitAsync(TestContext.Current.CancellationToken);

        var waiting = pace.WaitAsync(TestContext.Current.CancellationToken).AsTask();

        Assert.True(waiting.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task WaitAsync_ReadAfterTheBurst_WaitsUntilTheRefill()
    {
        var pace = await SpendTheBurstAsync(TestContext.Current.CancellationToken);
        var waiting = pace.WaitAsync(TestContext.Current.CancellationToken).AsTask();

        Time.Advance(Refill - Tick);

        Assert.False(waiting.IsCompleted);
    }

    [Fact]
    public async Task WaitAsync_ReadAfterTheBurst_CompletesAtTheRefill()
    {
        var pace = await SpendTheBurstAsync(TestContext.Current.CancellationToken);
        var waiting = pace.WaitAsync(TestContext.Current.CancellationToken).AsTask();

        Time.Advance(Refill);

        await waiting;
        Assert.True(waiting.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task WaitAsync_ReadAQuarterOfASecondAfterTheBurst_CompletesAtOnce()
    {
        var pace = await SpendTheBurstAsync(TestContext.Current.CancellationToken);
        Time.Advance(Refill);

        var waiting = pace.WaitAsync(TestContext.Current.CancellationToken).AsTask();

        Assert.True(waiting.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task WaitAsync_ReadsAfterAQuietSecond_CompleteAtOnceForAWholeBurst()
    {
        var pace = await SpendTheBurstAsync(TestContext.Current.CancellationToken);
        var quiet = TimeSpan.FromSeconds(1);
        Time.Advance(quiet);
        await pace.WaitAsync(TestContext.Current.CancellationToken);

        var waiting = pace.WaitAsync(TestContext.Current.CancellationToken).AsTask();

        Assert.True(waiting.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task WaitAsync_ThirdReadAfterAQuietSecond_WaitsForTheRefill()
    {
        var pace = await SpendTheBurstAsync(TestContext.Current.CancellationToken);
        var quiet = TimeSpan.FromSeconds(1);
        Time.Advance(quiet);
        await pace.WaitAsync(TestContext.Current.CancellationToken);
        await pace.WaitAsync(TestContext.Current.CancellationToken);

        var waiting = pace.WaitAsync(TestContext.Current.CancellationToken).AsTask();

        Assert.False(waiting.IsCompleted);
    }

    [Fact]
    public async Task WaitAsync_TokenCanceledWhileWaiting_ThrowsOperationCanceled()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        var pace = await SpendTheBurstAsync(source.Token);
        var waiting = pace.WaitAsync(source.Token).AsTask();

        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
    }

    #endregion
}
