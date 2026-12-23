// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Diagnostics;
using Xunit;

namespace NCode.Coordination.Testing;

/// <summary>
/// The base of the contract suites: it creates the provider under test for each test and gives each test a keyspace of
/// its own.
/// </summary>
/// <remarks>
/// A provider's test project derives a sealed class from a suite and overrides <see cref="CreateTargetAsync"/>. The
/// provider is disposed after each test when it implements <see cref="IAsyncDisposable"/> or
/// <see cref="IDisposable"/>.
/// </remarks>
public abstract class ProviderContractTests : IAsyncLifetime
{
    /// <summary>
    /// Gets the duration of <see cref="ShortTimeToLive"/>, 2 seconds.
    /// </summary>
    protected static TimeSpan ShortDuration { get; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Gets the time to live of the states that a test lets expire, 2 seconds.
    /// </summary>
    protected static TimeToLive ShortTimeToLive { get; } = new(ShortDuration);

    /// <summary>
    /// Gets how far a test advances the clock to show that a short time to live has not ended, 1 second.
    /// </summary>
    protected static TimeSpan StillAlive { get; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Gets how far a test advances the clock, after <see cref="StillAlive"/>, to show that a short time to live has
    /// ended, 2 seconds.
    /// </summary>
    protected static TimeSpan PastExpiry { get; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Gets the duration of <see cref="RenewedTimeToLive"/>, 4 seconds.
    /// </summary>
    private static TimeSpan RenewedDuration { get; } = TimeSpan.FromSeconds(4);

    /// <summary>
    /// Gets the time to live of a grant that a test renews, 4 seconds: long enough that a loaded machine renews the
    /// grant a second or more before it ends, and checks the renewal a second or more before the renewed grant ends.
    /// </summary>
    private protected static TimeToLive RenewedTimeToLive { get; } = new(RenewedDuration);

    /// <summary>
    /// Gets how far a test advances the clock before it renews a grant of <see cref="RenewedTimeToLive"/>, 2 seconds.
    /// </summary>
    private protected static TimeSpan BeforeRenewal { get; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Gets how far a test advances the clock after a renewal, 2.5 seconds, to stand past the end of the grant's first
    /// time to live and before the end of its renewed one.
    /// </summary>
    private protected static TimeSpan PastFirstEnd { get; } = TimeSpan.FromSeconds(2.5);

    /// <summary>
    /// Gets how far a test advances the clock after <see cref="PastFirstEnd"/>, 2.5 seconds, to stand past the end of
    /// the renewed time to live.
    /// </summary>
    private protected static TimeSpan PastRenewedEnd { get; } = TimeSpan.FromSeconds(2.5);

    /// <summary>
    /// Gets the duration of <see cref="CheckedTimeToLive"/>, 4 seconds.
    /// </summary>
    private static TimeSpan CheckedDuration { get; } = TimeSpan.FromSeconds(4);

    /// <summary>
    /// Gets the time to live of a state that a test checks while it lives and then lets expire, such as a record it
    /// reads or a grant it finds still held, 4 seconds: long enough that a loaded machine writes and checks the state
    /// a second or more before it ends.
    /// </summary>
    private protected static TimeToLive CheckedTimeToLive { get; } = new(CheckedDuration);

    /// <summary>
    /// Gets how far a test advances the clock to show that a state of <see cref="CheckedTimeToLive"/> has not ended,
    /// 2 seconds.
    /// </summary>
    private protected static TimeSpan CheckedStillAlive { get; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Gets how far a test advances the clock, after <see cref="CheckedStillAlive"/>, to show that a state of
    /// <see cref="CheckedTimeToLive"/> has ended, 3 seconds.
    /// </summary>
    private protected static TimeSpan CheckedPastExpiry { get; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Gets the duration of <see cref="LongTimeToLive"/>, 30 seconds.
    /// </summary>
    private static TimeSpan LongDuration { get; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets a time to live that no test outlasts, 30 seconds.
    /// </summary>
    protected static TimeToLive LongTimeToLive { get; } = new(LongDuration);

    /// <summary>
    /// Gets the extensions that no provider knows.
    /// </summary>
    private static ImmutableDictionary<string, string> UnknownExtensions { get; } =
        ImmutableDictionary<string, string>.Empty.Add("conformance.unknown", "on");

    /// <summary>
    /// Gets options with an extension that no provider knows.
    /// </summary>
    protected static OperationOptions UnknownExtension { get; } =
        new() { Extensions = UnknownExtensions };

    /// <summary>
    /// Gets the cancellation token of the running test.
    /// </summary>
    protected static CancellationToken TestCancellationToken =>
        TestContext.Current.CancellationToken;

    /// <summary>
    /// Creates a keyspace that no other test uses.
    /// </summary>
    /// <returns>The keyspace.</returns>
    protected static Keyspace CreateUniqueKeyspace()
    {
        var id = Guid.NewGuid();
        var segment = KeySegment.FromGuid(id);
        return new Keyspace("conformance", segment);
    }

    /// <summary>
    /// Gets the keyspace of this test, which no other test uses, so tests that share a server never meet.
    /// </summary>
    protected Keyspace Keyspace { get; } = CreateUniqueKeyspace();

    /// <summary>
    /// Gets or sets the target that the running test created, or null before the test starts.
    /// </summary>
    private ConformanceTarget? CurrentTarget { get; set; }

    /// <summary>
    /// Gets the target of the running test.
    /// </summary>
    /// <exception cref="InvalidOperationException">The test has not started.</exception>
    protected ConformanceTarget Target =>
        CurrentTarget
        ?? throw new InvalidOperationException("The target is created when the test starts.");

    /// <summary>
    /// Gets the time to live of a session that a test lets end: the one the target's session timing gives, or
    /// <see cref="ShortTimeToLive"/> when advancing the clock ends a session.
    /// </summary>
    private protected TimeToLive EndingSessionTimeToLive =>
        Target.SessionTiming?.TimeToLive ?? ShortTimeToLive;

    /// <summary>
    /// Gets the time to live of a session that a test renews before it ends: the one the target's session timing
    /// gives, or <see cref="RenewedTimeToLive"/> when advancing the clock ends a session.
    /// </summary>
    private protected TimeToLive RenewedSessionTimeToLive =>
        Target.SessionTiming?.TimeToLive ?? RenewedTimeToLive;

    /// <summary>
    /// Creates the provider under test, and optionally a way to advance its clock, for one test.
    /// </summary>
    /// <param name="cancellationToken">A token that cancels the creation.</param>
    /// <returns>The target of the test.</returns>
    protected abstract ValueTask<ConformanceTarget> CreateTargetAsync(
        CancellationToken cancellationToken
    );

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        CurrentTarget = await CreateTargetAsync(TestContext.Current.CancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        var provider = CurrentTarget?.Provider;
        if (provider is IAsyncDisposable asyncDisposable)
        {
            await asyncDisposable.DisposeAsync();
        }
        else if (provider is IDisposable disposable)
        {
            disposable.Dispose();
        }

        // CA1816: a derived suite may declare a finalizer, which disposal suppresses here.
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Creates a key in this test's keyspace.
    /// </summary>
    /// <param name="segments">The segments of the key.</param>
    /// <returns>The key.</returns>
    protected CoordinationKey CreateKey(params IEnumerable<KeySegment> segments) =>
        Keyspace.CreateKey(segments);

    /// <summary>
    /// Gets what the provider declares for a primitive, and skips the test when the provider does not support the
    /// primitive or does not list it.
    /// </summary>
    /// <param name="primitive">The primitive the test exercises.</param>
    /// <returns>What the provider declares for the primitive.</returns>
    protected PrimitiveSupport GetSupport(Primitive primitive)
    {
        foreach (var support in Target.Provider.Declaration.Primitives)
        {
            if (!support.Primitive.Equals(primitive))
            {
                continue;
            }

            if (!support.IsSupported)
            {
                Assert.Skip(
                    $"The provider does not support the primitive '{primitive.Name}': {support.UnsupportedReason}"
                );
            }

            return support;
        }

        Assert.Skip($"The provider does not declare the primitive '{primitive.Name}'.");
        throw new UnreachableException();
    }

    /// <summary>
    /// Gets whether the provider declares a guarantee for a primitive, and skips the test when the provider does not
    /// support the primitive or does not list it.
    /// </summary>
    /// <param name="primitive">The primitive the test exercises.</param>
    /// <param name="guarantee">The guarantee to look for.</param>
    /// <returns>True when the provider declares the guarantee for the primitive.</returns>
    protected bool Declares(Primitive primitive, Guarantee guarantee)
    {
        var support = GetSupport(primitive);
        return support.Guarantees.Contains(guarantee);
    }

    /// <summary>
    /// Gets whether the provider keeps a guarantee for a primitive, because it declares the guarantee or declares one
    /// that implies it, and skips the test when the provider does not support the primitive or does not list it.
    /// </summary>
    /// <param name="primitive">The primitive the test exercises.</param>
    /// <param name="guarantee">The guarantee to look for.</param>
    /// <returns>True when the provider declares the guarantee, or a guarantee that implies it, for the primitive.</returns>
    private protected bool Keeps(Primitive primitive, Guarantee guarantee)
    {
        var support = GetSupport(primitive);
        var pending = new Stack<Guarantee>(support.Guarantees);
        var visited = new HashSet<Guarantee>();

        while (pending.TryPop(out var current))
        {
            if (current.Equals(guarantee))
            {
                return true;
            }

            if (!visited.Add(current))
            {
                continue;
            }

            foreach (var definition in Guarantees.Definitions)
            {
                if (!definition.Guarantee.Equals(current))
                {
                    continue;
                }

                foreach (var implied in definition.Implies)
                {
                    pending.Push(implied);
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Skips the test unless the provider keeps linearizable consistency for a primitive within one process.
    /// </summary>
    /// <param name="primitive">The primitive the test exercises.</param>
    private protected void SkipUnlessLinearizable(Primitive primitive)
    {
        var keeps = Keeps(primitive, Guarantees.LinearizableWithinProcess);
        Assert.SkipUnless(
            keeps,
            $"The provider declares no linearizable consistency for the primitive '{primitive.Name}'."
        );
    }

    /// <summary>
    /// Gets the delegate that drops the provider's connections, and skips the test when the target cannot drop them.
    /// </summary>
    /// <returns>The delegate that drops every connection the provider has to its server.</returns>
    private protected Func<CancellationToken, ValueTask> GetDropConnections()
    {
        var drop = Target.DropConnections;
        if (drop is null)
        {
            Assert.Skip("The target cannot drop its provider's connections.");
            throw new UnreachableException();
        }

        return drop;
    }

    /// <summary>
    /// Creates the two keys, in this test's keyspace, that a concurrent run spreads its calls over.
    /// </summary>
    /// <returns>The two keys.</returns>
    private protected ImmutableArray<CoordinationKey> CreateRunKeys() =>
        [CreateKey("run", "0"), CreateKey("run", "1")];

    /// <summary>
    /// Gets the provider's service for a primitive, and skips the test when the provider does not support the
    /// primitive or does not list it.
    /// </summary>
    /// <typeparam name="TService">The interface of the primitive.</typeparam>
    /// <param name="primitive">The primitive the test exercises.</param>
    /// <returns>The provider's service.</returns>
    /// <remarks>
    /// The test fails when the provider declares the primitive supported but serves no service for it.
    /// </remarks>
    protected TService GetService<TService>(Primitive primitive)
        where TService : class
    {
        // Called for its skip: the test skips when the provider does not support or list the primitive.
        _ = GetSupport(primitive);

        var service = Target.Provider.GetPrimitiveService(typeof(TService)) as TService;
        Assert.NotNull(service);
        return service;
    }

    /// <summary>
    /// Moves the provider's clock forward, and skips the test when the target cannot advance it.
    /// </summary>
    /// <param name="duration">How far to move the clock.</param>
    /// <param name="cancellationToken">A token that cancels the move.</param>
    /// <returns>A task that completes when the clock has moved.</returns>
    protected async ValueTask AdvanceClockAsync(
        TimeSpan duration,
        CancellationToken cancellationToken
    )
    {
        var advance = Target.AdvanceClock;
        if (advance is null)
        {
            Assert.Skip("The target cannot advance its provider's clock.");
            return;
        }

        await advance(duration, cancellationToken);
    }

    /// <summary>
    /// Lets as much of a session's time to live pass as a test does to show that the session is still alive: it
    /// advances the clock by <see cref="StillAlive"/>, or waits half the time to live when the target's server times
    /// its sessions.
    /// </summary>
    /// <param name="cancellationToken">A token that cancels the wait.</param>
    /// <returns>A task that completes when the time has passed.</returns>
    private protected ValueTask PassSessionStillAliveAsync(CancellationToken cancellationToken)
    {
        var wait = Target.SessionTiming?.StillAlive;

        return PassSessionTimeAsync(StillAlive, wait, cancellationToken);
    }

    /// <summary>
    /// Lets as much of a renewed session's time to live pass as a test does before it renews the session ahead of its
    /// end: it advances the clock by <see cref="BeforeRenewal"/>, or waits three quarters of the time to live when the
    /// target's server times its sessions.
    /// </summary>
    /// <param name="cancellationToken">A token that cancels the wait.</param>
    /// <returns>A task that completes when the time has passed.</returns>
    private protected ValueTask PassSessionBeforeRenewalAsync(CancellationToken cancellationToken)
    {
        var wait = Target.SessionTiming?.BeforeExpiry;

        return PassSessionTimeAsync(BeforeRenewal, wait, cancellationToken);
    }

    /// <summary>
    /// Lets as much time pass after a renewal as a test does to show that the session outlives its first time to
    /// live: it advances the clock by <see cref="PastFirstEnd"/>, or waits half the time to live when the target's
    /// server times its sessions.
    /// </summary>
    /// <param name="cancellationToken">A token that cancels the wait.</param>
    /// <returns>A task that completes when the time has passed.</returns>
    private protected ValueTask PassSessionPastFirstEndAsync(CancellationToken cancellationToken)
    {
        var wait = Target.SessionTiming?.StillAlive;

        return PassSessionTimeAsync(PastFirstEnd, wait, cancellationToken);
    }

    /// <summary>
    /// Lets the rest of a renewed session's life pass after <see cref="PassSessionPastFirstEndAsync"/>, so the session
    /// has ended: it advances the clock by <see cref="PastRenewedEnd"/>, or waits the rest of the longest end when
    /// the target's server times its sessions.
    /// </summary>
    /// <param name="cancellationToken">A token that cancels the wait.</param>
    /// <returns>A task that completes when the time has passed.</returns>
    private protected ValueTask PassSessionPastRenewedEndAsync(CancellationToken cancellationToken)
    {
        var wait = Target.SessionTiming?.PastExpiry;

        return PassSessionTimeAsync(PastRenewedEnd, wait, cancellationToken);
    }

    /// <summary>
    /// Lets the rest of a session's life pass after <see cref="PassSessionStillAliveAsync"/>, so the session has ended:
    /// it advances the clock by <see cref="PastExpiry"/>, or waits the rest of the longest end when the target's server
    /// times its sessions.
    /// </summary>
    /// <param name="cancellationToken">A token that cancels the wait.</param>
    /// <returns>A task that completes when the time has passed.</returns>
    private protected ValueTask PassSessionExpiryAsync(CancellationToken cancellationToken)
    {
        var wait = Target.SessionTiming?.PastExpiry;

        return PassSessionTimeAsync(PastExpiry, wait, cancellationToken);
    }

    /// <summary>
    /// Waits in real time when the target's server times its sessions, and otherwise advances the provider's clock.
    /// </summary>
    /// <param name="advance">How far to move the clock when the target's clock advance ends a session.</param>
    /// <param name="wait">
    /// How long to wait in real time, or null when the target's clock advance ends a session.
    /// </param>
    /// <param name="cancellationToken">A token that cancels the wait or the move.</param>
    /// <returns>A task that completes when the time has passed.</returns>
    private async ValueTask PassSessionTimeAsync(
        TimeSpan advance,
        TimeSpan? wait,
        CancellationToken cancellationToken
    )
    {
        if (wait is { } duration)
        {
            await Task.Delay(duration, cancellationToken);
            return;
        }

        await AdvanceClockAsync(advance, cancellationToken);
    }
}
