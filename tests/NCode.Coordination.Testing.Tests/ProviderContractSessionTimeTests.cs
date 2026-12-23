// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Testing.Tests;

public sealed class ProviderContractSessionTimeTests
{
    private static TimeSpan TwoSeconds { get; } = TimeSpan.FromSeconds(2);

    private static TimeSpan TwoAndAHalfSeconds { get; } = TimeSpan.FromSeconds(2.5);

    private static TimeSpan TenSeconds { get; } = TimeSpan.FromSeconds(10);

    private static TimeSpan TwentyFiveSeconds { get; } = TimeSpan.FromSeconds(25);

    private static TimeToLive SessionTimeToLive { get; } = new(TenSeconds);

    private static SessionTiming Timing { get; } = new(SessionTimeToLive, TwentyFiveSeconds);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Probe CreateProbe(List<TimeSpan> advances, SessionTiming? timing)
    {
        var provider = new IdleProvider();
        var target = new ConformanceTarget(provider)
        {
            AdvanceClock = (duration, _) =>
            {
                advances.Add(duration);
                return ValueTask.CompletedTask;
            },
            SessionTiming = timing,
        };

        return new Probe(target);
    }

    #region PassSessionStillAliveAsync Tests

    [Fact]
    public async Task PassSessionStillAliveAsync_TimedTarget_WaitsInRealTimeInsteadOfAdvancingTheClock()
    {
        List<TimeSpan> advances = [];
        await using var probe = CreateProbe(advances, Timing);
        await probe.InitializeAsync();
        using var source = new CancellationTokenSource();

        var waiting = probe.StillAliveAsync(source.Token).AsTask();
        Assert.False(waiting.IsCompleted);
        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        Assert.Empty(advances);
    }

    #endregion

    #region PassSessionBeforeRenewalAsync Tests

    [Fact]
    public async Task PassSessionBeforeRenewalAsync_TimedTarget_WaitsInRealTimeInsteadOfAdvancingTheClock()
    {
        List<TimeSpan> advances = [];
        await using var probe = CreateProbe(advances, Timing);
        await probe.InitializeAsync();
        using var source = new CancellationTokenSource();

        var waiting = probe.BeforeRenewalAsync(source.Token).AsTask();
        Assert.False(waiting.IsCompleted);
        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        Assert.Empty(advances);
    }

    [Fact]
    public async Task PassSessionBeforeRenewalAsync_UntimedTarget_AdvancesTheClockTwoSeconds()
    {
        List<TimeSpan> advances = [];
        await using var probe = CreateProbe(advances, null);
        await probe.InitializeAsync();

        await probe.BeforeRenewalAsync(Token);

        var advance = Assert.Single(advances);
        Assert.Equal(TwoSeconds, advance);
    }

    #endregion

    #region PassSessionPastFirstEndAsync Tests

    [Fact]
    public async Task PassSessionPastFirstEndAsync_TimedTarget_WaitsInRealTimeInsteadOfAdvancingTheClock()
    {
        List<TimeSpan> advances = [];
        await using var probe = CreateProbe(advances, Timing);
        await probe.InitializeAsync();
        using var source = new CancellationTokenSource();

        var waiting = probe.PastFirstEndAsync(source.Token).AsTask();
        Assert.False(waiting.IsCompleted);
        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        Assert.Empty(advances);
    }

    [Fact]
    public async Task PassSessionPastFirstEndAsync_UntimedTarget_AdvancesTheClockTwoAndAHalfSeconds()
    {
        List<TimeSpan> advances = [];
        await using var probe = CreateProbe(advances, null);
        await probe.InitializeAsync();

        await probe.PastFirstEndAsync(Token);

        var advance = Assert.Single(advances);
        Assert.Equal(TwoAndAHalfSeconds, advance);
    }

    #endregion

    #region PassSessionPastRenewedEndAsync Tests

    [Fact]
    public async Task PassSessionPastRenewedEndAsync_TimedTarget_WaitsInRealTimeInsteadOfAdvancingTheClock()
    {
        List<TimeSpan> advances = [];
        await using var probe = CreateProbe(advances, Timing);
        await probe.InitializeAsync();
        using var source = new CancellationTokenSource();

        var waiting = probe.PastRenewedEndAsync(source.Token).AsTask();
        Assert.False(waiting.IsCompleted);
        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        Assert.Empty(advances);
    }

    [Fact]
    public async Task PassSessionPastRenewedEndAsync_UntimedTarget_AdvancesTheClockTwoAndAHalfSeconds()
    {
        List<TimeSpan> advances = [];
        await using var probe = CreateProbe(advances, null);
        await probe.InitializeAsync();

        await probe.PastRenewedEndAsync(Token);

        var advance = Assert.Single(advances);
        Assert.Equal(TwoAndAHalfSeconds, advance);
    }

    #endregion

    #region PassSessionExpiryAsync Tests

    [Fact]
    public async Task PassSessionExpiryAsync_TimedTarget_WaitsInRealTimeInsteadOfAdvancingTheClock()
    {
        List<TimeSpan> advances = [];
        await using var probe = CreateProbe(advances, Timing);
        await probe.InitializeAsync();
        using var source = new CancellationTokenSource();

        var waiting = probe.ExpiryAsync(source.Token).AsTask();
        Assert.False(waiting.IsCompleted);
        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        Assert.Empty(advances);
    }

    #endregion

    /// <summary>
    /// The base of the contract suites over a target that the test gives it, with its session waits exposed.
    /// </summary>
    private sealed class Probe(ConformanceTarget target) : ProviderContractTests
    {
        /// <inheritdoc />
        protected override ValueTask<ConformanceTarget> CreateTargetAsync(
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(target);

        public ValueTask StillAliveAsync(CancellationToken cancellationToken) =>
            PassSessionStillAliveAsync(cancellationToken);

        public ValueTask BeforeRenewalAsync(CancellationToken cancellationToken) =>
            PassSessionBeforeRenewalAsync(cancellationToken);

        public ValueTask PastFirstEndAsync(CancellationToken cancellationToken) =>
            PassSessionPastFirstEndAsync(cancellationToken);

        public ValueTask PastRenewedEndAsync(CancellationToken cancellationToken) =>
            PassSessionPastRenewedEndAsync(cancellationToken);

        public ValueTask ExpiryAsync(CancellationToken cancellationToken) =>
            PassSessionExpiryAsync(cancellationToken);
    }
}
