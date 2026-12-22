// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;

namespace NCode.Coordination.Consul;

/// <summary>
/// The provider that keeps primitives in Consul, through its HTTP API. It declares every primitive unsupported until
/// the story of the primitive lands.
/// </summary>
// ADR-1038 rule 1.
internal sealed class ConsulProvider : ICoordinationProvider, IAsyncDisposable, IDisposable
{
    /// <summary>
    /// The name that the provider declares.
    /// </summary>
    internal const string Name = "consul";

    /// <summary>
    /// The reason that the provider gives for every primitive it declares unsupported.
    /// </summary>
    internal const string NotBuiltReason =
        "The Consul provider doesn't serve this primitive yet: its story under https://github.com/NCodeGroup/Coordination/issues/77 hasn't landed.";

    /// <summary>
    /// Gets the jitter that draws the delay before the first sweep of a provider that the public constructor creates.
    /// </summary>
    private static IConsulJitter RandomJitter { get; } = new ConsulRandomJitter();

    /// <summary>
    /// Creates the provider and the services that share its seam to Consul, whose first sweep runs at a random point
    /// of the sweep interval.
    /// </summary>
    /// <remarks>
    /// The constructor does no I/O: it sends nothing to Consul, and the first request goes out when the host's start
    /// probes the provider.
    /// </remarks>
    /// <param name="transport">
    /// The transport whose client sends the requests. The provider disposes it, which disposes the client only when the
    /// transport owns it.
    /// </param>
    /// <param name="profile">The profile that the datacenter must match.</param>
    /// <param name="settings">The settings of the provider.</param>
    /// <param name="host">What the provider takes from its host: its logger factory and its clock.</param>
    /// <exception cref="ArgumentNullException">
    /// The transport, the profile, the settings or the host services are null.
    /// </exception>
    public ConsulProvider(
        ConsulTransport transport,
        ConsulProfile profile,
        ConsulSettings settings,
        ConsulHostServices host
    )
        : this(transport, profile, settings, host, RandomJitter) { }

    /// <summary>
    /// Creates the provider and the services that share its seam to Consul, whose first sweep runs after the delay
    /// that a jitter draws.
    /// </summary>
    /// <remarks>
    /// The constructor does no I/O: it sends nothing to Consul, and the first request goes out when the host's start
    /// probes the provider.
    /// </remarks>
    /// <param name="transport">
    /// The transport whose client sends the requests. The provider disposes it, which disposes the client only when the
    /// transport owns it.
    /// </param>
    /// <param name="profile">The profile that the datacenter must match.</param>
    /// <param name="settings">The settings of the provider.</param>
    /// <param name="host">What the provider takes from its host: its logger factory and its clock.</param>
    /// <param name="jitter">The jitter that draws the delay before the first sweep, up to the sweep interval.</param>
    /// <exception cref="ArgumentNullException">
    /// The transport, the profile, the settings, the host services or the jitter are null.
    /// </exception>
    internal ConsulProvider(
        ConsulTransport transport,
        ConsulProfile profile,
        ConsulSettings settings,
        ConsulHostServices host,
        IConsulJitter jitter
    )
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(jitter);

        Transport = transport;
        Profile = profile;
        Server = new ConsulServer(transport, settings);
        Keys = new ConsulKeys(settings.KeyPrefix);
        Expiry = new ConsulExpiryIndex(Keys);
        Tokens = new ConsulRandomTokens();
        Sweeper = CreateSweeper(settings.SweepInterval, host, jitter);
        var declared = Declare();
        Declaration = new ProviderDeclaration(Name, declared) { Profile = profile.Name };
    }

    /// <summary>
    /// Gets the seam that sends the requests to Consul.
    /// </summary>
    internal ConsulServer Server { get; }

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    internal ConsulKeys Keys { get; }

    /// <summary>
    /// Gets the index that records the expiry of the keys that carry a deadline.
    /// </summary>
    internal ConsulExpiryIndex Expiry { get; }

    /// <summary>
    /// Gets the loop that sweeps the expired keys, or null when the sweep is off.
    /// </summary>
    internal ConsulSweeper? Sweeper { get; }

    /// <summary>
    /// Gets the transport whose client sends the requests, which the provider disposes.
    /// </summary>
    private ConsulTransport Transport { get; }

    /// <summary>
    /// Gets the profile that the probe checks the datacenter against.
    /// </summary>
    private ConsulProfile Profile { get; }

    /// <summary>
    /// Gets the source of the tokens that name the probe's keys.
    /// </summary>
    private IConsulTokens Tokens { get; }

    /// <inheritdoc />
    public ProviderDeclaration Declaration { get; }

    /// <summary>
    /// Returns what the provider declares for every primitive: nothing is built yet, so each is unsupported.
    /// </summary>
    /// <returns>Each of <see cref="Primitives.All"/>, unsupported with <see cref="NotBuiltReason"/>.</returns>
    internal static ImmutableArray<PrimitiveSupport> Declare()
    {
        var all = Primitives.All;
        var declared = ImmutableArray.CreateBuilder<PrimitiveSupport>(all.Length);
        foreach (var primitive in all)
        {
            var support = PrimitiveSupport.Unsupported(primitive, NotBuiltReason);
            declared.Add(support);
        }

        return declared.MoveToImmutable();
    }

    /// <inheritdoc />
    public object? GetPrimitiveService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);

        return null;
    }

    /// <inheritdoc />
    public async ValueTask ProbeAsync(CancellationToken cancellationToken)
    {
        await new ConsulProbe(Server, Keys, Profile, Tokens)
            .RunAsync(cancellationToken)
            .ConfigureAwait(false);
        Sweeper?.Start();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Sweeper is not null)
        {
            await Sweeper.DisposeAsync().ConfigureAwait(false);
        }

        Transport.Dispose();
    }

    /// <inheritdoc />
    /// <remarks>
    /// Stops the sweep of the expired keys without waiting for a sweep under way to end; only
    /// <see cref="DisposeAsync"/> waits for it.
    /// </remarks>
    public void Dispose()
    {
        Sweeper?.Dispose();
        Transport.Dispose();
    }

    /// <summary>
    /// Creates the loop that sweeps the expired keys, whose first sweep runs after a delay that the jitter draws from
    /// 0 to the interval.
    /// </summary>
    /// <param name="interval">The time between the sweeps, or <see cref="Timeout.InfiniteTimeSpan"/> for none.</param>
    /// <param name="host">What the provider takes from its host.</param>
    /// <param name="jitter">The jitter that draws the delay before the first sweep.</param>
    /// <returns>The sweeper, which isn't started, or null when the interval is infinite.</returns>
    private ConsulSweeper? CreateSweeper(
        TimeSpan interval,
        ConsulHostServices host,
        IConsulJitter jitter
    )
    {
        if (interval == Timeout.InfiniteTimeSpan)
        {
            return null;
        }

        var loggerFactory = host.LoggerFactory;
        var sweepLogger = loggerFactory.CreateLogger<ConsulSweep>();
        var sweeperLogger = loggerFactory.CreateLogger<ConsulSweeper>();
        var sweep = new ConsulSweep(Server, Keys, host.Time, sweepLogger);
        var firstDelay = jitter.Next(interval);
        var schedule = new ConsulSweepSchedule { FirstDelay = firstDelay, Interval = interval };

        return new ConsulSweeper(sweep.SweepAsync, schedule, host.Time, sweeperLogger);
    }
}
