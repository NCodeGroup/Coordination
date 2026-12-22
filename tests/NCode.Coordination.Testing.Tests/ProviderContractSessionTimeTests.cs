// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Testing.Tests;

public sealed class ProviderContractSessionTimeTests
{
    private static TimeSpan TenSeconds { get; } = TimeSpan.FromSeconds(10);

    private static TimeSpan TwentyFiveSeconds { get; } = TimeSpan.FromSeconds(25);

    private static TimeToLive SessionTimeToLive { get; } = new(TenSeconds);

    private static SessionTiming Timing { get; } = new(SessionTimeToLive, TwentyFiveSeconds);

    private static Probe CreateProbe(List<TimeSpan> advances)
    {
        var provider = new IdleProvider();
        var target = new ConformanceTarget(provider)
        {
            AdvanceClock = (duration, _) =>
            {
                advances.Add(duration);
                return ValueTask.CompletedTask;
            },
            SessionTiming = Timing,
        };

        return new Probe(target);
    }

    #region PassSessionStillAliveAsync Tests

    [Fact]
    public async Task PassSessionStillAliveAsync_TimedTarget_WaitsInRealTimeInsteadOfAdvancingTheClock()
    {
        List<TimeSpan> advances = [];
        await using var probe = CreateProbe(advances);
        await probe.InitializeAsync();
        using var source = new CancellationTokenSource();

        var waiting = probe.StillAliveAsync(source.Token).AsTask();
        Assert.False(waiting.IsCompleted);
        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        Assert.Empty(advances);
    }

    #endregion

    #region PassSessionBeforeExpiryAsync Tests

    [Fact]
    public async Task PassSessionBeforeExpiryAsync_TimedTarget_WaitsInRealTimeInsteadOfAdvancingTheClock()
    {
        List<TimeSpan> advances = [];
        await using var probe = CreateProbe(advances);
        await probe.InitializeAsync();
        using var source = new CancellationTokenSource();

        var waiting = probe.BeforeExpiryAsync(source.Token).AsTask();
        Assert.False(waiting.IsCompleted);
        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        Assert.Empty(advances);
    }

    #endregion

    #region PassSessionExpiryAsync Tests

    [Fact]
    public async Task PassSessionExpiryAsync_TimedTarget_WaitsInRealTimeInsteadOfAdvancingTheClock()
    {
        List<TimeSpan> advances = [];
        await using var probe = CreateProbe(advances);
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

        public ValueTask BeforeExpiryAsync(CancellationToken cancellationToken) =>
            PassSessionBeforeExpiryAsync(cancellationToken);

        public ValueTask ExpiryAsync(CancellationToken cancellationToken) =>
            PassSessionExpiryAsync(cancellationToken);
    }
}
