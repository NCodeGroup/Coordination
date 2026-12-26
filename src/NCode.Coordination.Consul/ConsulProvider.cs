// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Frozen;
using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using NCode.Coordination.Consul.Claims;
using NCode.Coordination.Consul.Counters;
using NCode.Coordination.Consul.Elections;
using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Membership;
using NCode.Coordination.Consul.Notifications;
using NCode.Coordination.Consul.Occurrences;
using NCode.Coordination.Consul.Ownership;
using NCode.Coordination.Consul.Records;
using NCode.Coordination.Consul.Sequences;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Sessions;
using NCode.Coordination.Consul.Sets;
using NCode.Coordination.Consul.Tallies;
using NCode.Coordination.Consul.Watches;

namespace NCode.Coordination.Consul;

/// <summary>
/// The provider that keeps primitives in Consul, through its HTTP API. It serves every primitive but transactions,
/// which it declares unsupported, since Consul's transactions compare no values and have no else branch.
/// </summary>
// ADR-1038 rule 1.
internal class ConsulProvider : ICoordinationProvider, IAsyncDisposable, IDisposable
{
    /// <summary>
    /// The name that the provider declares.
    /// </summary>
    internal const string Name = "consul";

    /// <summary>
    /// The reason that the provider gives for declaring transactions unsupported.
    /// </summary>
    internal const string TransactionsReason =
        "Consul's transactions compare no values and have no else branch, so the Consul provider doesn't serve transactions of conditions and two branches of writes.";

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

        // The waits between the attempts of an operation run on the system clock: a host's clock may be a test's,
        // which moves only when the test moves it, and the deadlines alone are measured on the host's clock.
        var conflicts = new ConsulConflicts(
            settings.MaxConflictAttempts,
            TimeProvider.System,
            jitter
        );
        Store = new ConsulStore
        {
            Server = Server,
            Keys = Keys,
            Expiry = Expiry,
            Time = host.Time,
            Conflicts = conflicts,
        };

        // A watch's pauses run on the system clock too, as the waits between attempts do.
        var watchLogger = host.LoggerFactory.CreateLogger<ConsulWatches>();
        Watches = new ConsulWatches(Store, TimeProvider.System, watchLogger);

        // A wait for a turn is bounded on the system clock too, as each of its requests is.
        var turnLogger = host.LoggerFactory.CreateLogger<ConsulTurns>();
        Turns = new ConsulTurns(Store, TimeProvider.System, turnLogger);
        var declared = Declare(profile);
        Declaration = new ProviderDeclaration(Name, declared) { Profile = profile.Name };
        Services = CreateServices();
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
    /// Gets what the services of the primitives share.
    /// </summary>
    internal ConsulStore Store { get; }

    /// <summary>
    /// Gets what the watches of the services share.
    /// </summary>
    internal ConsulWatches Watches { get; }

    /// <summary>
    /// Gets the turns that the provider takes to write counters, sequences and topics that other instances write too.
    /// </summary>
    internal ConsulTurns Turns { get; }

    /// <summary>
    /// Gets the transport whose client sends the requests, which the provider disposes.
    /// </summary>
    private ConsulTransport Transport { get; }

    /// <summary>
    /// Gets the profile that the probe checks the datacenter against.
    /// </summary>
    private ConsulProfile Profile { get; }

    /// <summary>
    /// Gets the source of the tokens that name the probe's keys and of the grants' owner tokens.
    /// </summary>
    private IConsulTokens Tokens { get; }

    /// <summary>
    /// Gets the primitive services by the interface that each implements.
    /// </summary>
    private FrozenDictionary<Type, object> Services { get; }

    /// <inheritdoc />
    public ProviderDeclaration Declaration { get; }

    /// <summary>
    /// Returns what the provider declares for every primitive: the guarantees of each it serves, and why it doesn't
    /// serve transactions.
    /// </summary>
    /// <param name="profile">The profile whose consistency and durability the provider declares.</param>
    /// <returns>Each of <see cref="Primitives.All"/>, in order.</returns>
    /// <exception cref="ArgumentNullException">The profile is null.</exception>
    internal static ImmutableArray<PrimitiveSupport> Declare(ConsulProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var all = Primitives.All;
        var declared = ImmutableArray.CreateBuilder<PrimitiveSupport>(all.Length);
        foreach (var primitive in all)
        {
            var support = Declare(primitive, profile);
            declared.Add(support);
        }

        return declared.MoveToImmutable();
    }

    /// <summary>
    /// Describes one primitive: the guarantees that the provider declares for it, or why it doesn't serve it.
    /// </summary>
    /// <param name="primitive">The primitive.</param>
    /// <param name="profile">The profile whose consistency and durability the provider declares.</param>
    /// <returns>The support of the primitive.</returns>
    // ADR-1014 rule 5, ADR-1039 rule 7, ADR-1040 rules 7 and 8, ADR-1041 rule 6 and ADR-1043 rule 9.
    private static PrimitiveSupport Declare(Primitive primitive, ConsulProfile profile)
    {
        if (
            primitive == Primitives.Occurrence
            || primitive == Primitives.Set
            || primitive == Primitives.Record
            || primitive == Primitives.Lease
            || primitive == Primitives.Semaphore
            || primitive == Primitives.Election
            || primitive == Primitives.Claim
        )
        {
            return PrimitiveSupport.Supported(
                primitive,
                profile.Consistency,
                profile.Durability,
                Guarantees.CallerClock
            );
        }

        if (primitive == Primitives.Session || primitive == Primitives.Membership)
        {
            return PrimitiveSupport.Supported(
                primitive,
                profile.Consistency,
                profile.Durability,
                Guarantees.ServerClock
            );
        }

        if (primitive == Primitives.Counter)
        {
            return PrimitiveSupport.Supported(
                primitive,
                profile.Consistency,
                profile.Durability,
                Guarantees.CallerClock,
                Guarantees.AtomicAcrossPartitions
            );
        }

        if (primitive == Primitives.Sequence)
        {
            return PrimitiveSupport.Supported(primitive, profile.Consistency, profile.Durability);
        }

        if (primitive == Primitives.RecordWatch)
        {
            return PrimitiveSupport.Supported(
                primitive,
                profile.Consistency,
                Guarantees.AtMostOnceWithGapDetection
            );
        }

        if (primitive == Primitives.Notification)
        {
            return PrimitiveSupport.Supported(primitive, Guarantees.AtMostOnceWithGapDetection);
        }

        // Transactions are the one primitive left, which the provider doesn't serve.
        return PrimitiveSupport.Unsupported(primitive, TransactionsReason);
    }

    /// <inheritdoc />
    public object? GetPrimitiveService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);

        return Services.GetValueOrDefault(serviceType);
    }

    private ConsulTallies<CounterIncrement[], CounterBatchResult> CounterTallies()
    {
        var runner = new ConsulCounterRunner(Store, Turns);

        return new ConsulTallies<CounterIncrement[], CounterBatchResult>(
            runner,
            ConsulCounterRunner.MaxCounters,
            int.MaxValue
        );
    }

    private ConsulTallies<ConsulSequenceAdd, long> SequenceTallies()
    {
        var runner = new ConsulSequenceRunner(Store, Turns);

        return new ConsulTallies<ConsulSequenceAdd, long>(
            runner,
            ConsulSequenceRunner.MaxSequences,
            int.MaxValue
        );
    }

    private ConsulTallies<ConsulTopicPublish, bool> TopicTallies()
    {
        var runner = new ConsulTopicRunner(Store, Turns);
        var messagesPerTopic = Server.Settings.MessagesPerTopic;
        var topicsPerGroup = ConsulTopicRunner.TopicsPerGroup(messagesPerTopic);

        return new ConsulTallies<ConsulTopicPublish, bool>(
            runner,
            topicsPerGroup,
            messagesPerTopic
        );
    }

    /// <summary>
    /// Creates the primitive services over what they share.
    /// </summary>
    /// <returns>The services by the interface that each implements.</returns>
    private FrozenDictionary<Type, object> CreateServices()
    {
        var counterTallies = CounterTallies();
        var sequenceTallies = SequenceTallies();
        var topicTallies = TopicTallies();
        var services = new Dictionary<Type, object>
        {
            [typeof(IOccurrenceService)] = new ConsulOccurrenceService(Store),
            [typeof(ICounterService)] = new ConsulCounterService(Store, counterTallies),
            [typeof(ISequenceService)] = new ConsulSequenceService(Store, sequenceTallies),
            [typeof(ISetService)] = new ConsulSetService(Store),
            [typeof(IRecordService)] = new ConsulRecordService(Store),
            [typeof(ISessionService)] = new ConsulSessionService(Store),
            [typeof(ILeaseService)] = new ConsulLeaseService(Store, Tokens),
            [typeof(ISemaphoreService)] = new ConsulSemaphoreService(Store, Tokens),
            [typeof(IClaimService)] = new ConsulClaimService(Store),
            [typeof(IElectionService)] = new ConsulElectionService(Store, Tokens, Watches),
            [typeof(IMembershipService)] = new ConsulMembershipService(Store, Watches),
            [typeof(IRecordWatchService)] = new ConsulRecordWatchService(Store, Watches),
            [typeof(INotificationService)] = new ConsulNotificationService(
                Store,
                Watches,
                topicTallies
            ),
        };

        return services.ToFrozenDictionary();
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
