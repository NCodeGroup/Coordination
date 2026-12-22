// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Testing.Tests;

public sealed class ConformanceTargetTests
{
    private static TimeSpan TenSeconds { get; } = TimeSpan.FromSeconds(10);

    private static TimeSpan TwentyFiveSeconds { get; } = TimeSpan.FromSeconds(25);

    private static TimeToLive TimeToLive { get; } = new(TenSeconds);

    private static SessionTiming Timing { get; } = new(TimeToLive, TwentyFiveSeconds);

    #region SessionTiming Property Tests

    [Fact]
    public void SessionTiming_NotSet_IsNull()
    {
        var provider = new IdleProvider();

        var target = new ConformanceTarget(provider);

        Assert.Null(target.SessionTiming);
    }

    [Fact]
    public void SessionTiming_Set_IsTheTimingGiven()
    {
        var provider = new IdleProvider();

        var target = new ConformanceTarget(provider) { SessionTiming = Timing };

        Assert.Same(Timing, target.SessionTiming);
    }

    #endregion

    /// <summary>
    /// A provider that declares no primitive and serves nothing.
    /// </summary>
    private sealed class IdleProvider : ICoordinationProvider
    {
        /// <inheritdoc />
        public ProviderDeclaration Declaration { get; } = new("idle", []);

        /// <inheritdoc />
        public object? GetPrimitiveService(Type serviceType) => null;

        /// <inheritdoc />
        public ValueTask ProbeAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }
}
