// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Testing;

/// <summary>
/// The provider a contract test runs against, created for that one test, and optionally a way to advance the
/// provider's clock.
/// </summary>
/// <param name="provider">The provider under test.</param>
/// <exception cref="ArgumentNullException">The provider is null.</exception>
public sealed class ConformanceTarget(ICoordinationProvider provider)
{
    /// <summary>
    /// Gets the provider under test.
    /// </summary>
    public ICoordinationProvider Provider { get; } =
        provider ?? throw new ArgumentNullException(nameof(provider));

    /// <summary>
    /// Gets a delegate that moves the provider's clock forward by the duration, by moving a fake clock or by waiting,
    /// or null when the provider's clock cannot be advanced.
    /// </summary>
    public Func<TimeSpan, CancellationToken, ValueTask>? AdvanceClock { get; init; }

    /// <summary>
    /// Gets a delegate that drops every connection the provider has to its server, so the calls in flight fail, or
    /// null when the provider has no connection to drop.
    /// </summary>
    public Func<CancellationToken, ValueTask>? DropConnections { get; init; }

    /// <summary>
    /// Gets how the provider's server times the sessions that it ends itself, or null when advancing the clock ends a
    /// session of two seconds.
    /// </summary>
    public SessionTiming? SessionTiming { get; init; }
}
