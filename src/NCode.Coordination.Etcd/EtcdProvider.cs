// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Frozen;
using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using NCode.Coordination.Etcd.Claims;
using NCode.Coordination.Etcd.Counters;
using NCode.Coordination.Etcd.Elections;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Membership;
using NCode.Coordination.Etcd.Notifications;
using NCode.Coordination.Etcd.Occurrences;
using NCode.Coordination.Etcd.Ownership;
using NCode.Coordination.Etcd.Records;
using NCode.Coordination.Etcd.Sequences;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Sessions;
using NCode.Coordination.Etcd.Sets;
using NCode.Coordination.Etcd.Tallies;
using NCode.Coordination.Etcd.Transactions;
using NCode.Coordination.Etcd.Watches;

namespace NCode.Coordination.Etcd;

/// <summary>
/// The provider that keeps primitives in etcd, through its JSON gateway. It serves every primitive.
/// </summary>
// ADR-1046 rule 1.
internal class EtcdProvider : ICoordinationProvider, IAsyncDisposable, IDisposable
{
    /// <summary>
    /// The name that the provider declares.
    /// </summary>
    internal const string Name = "etcd";

    /// <summary>
    /// Creates the provider and the services that share its seam to etcd.
    /// </summary>
    /// <remarks>
    /// The constructor does no I/O: it sends nothing to etcd, and the first request goes out when the host's start
    /// probes the provider.
    /// </remarks>
    /// <param name="transport">
    /// The transport whose client sends the requests. The provider disposes it, which disposes the client only when the
    /// transport owns it.
    /// </param>
    /// <param name="profile">The profile that the cluster must match.</param>
    /// <param name="settings">The settings of the provider.</param>
    /// <param name="credentials">The user that the provider authenticates with, or null when etcd needs none.</param>
    /// <param name="host">
    /// What the provider takes from its host: the factory of the loggers of the failures that the watches go on from,
    /// and the clock that the lease layer measures its leases on and the watches check on.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// The transport, the profile, the settings or the host services are null.
    /// </exception>
    public EtcdProvider(
        EtcdTransport transport,
        EtcdProfile profile,
        EtcdSettings settings,
        EtcdCredentials? credentials,
        EtcdHostServices host
    )
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(host);

        var time = host.Time;
        var loggerFactory = host.LoggerFactory;

        Transport = transport;
        Profile = profile;
        Server = new EtcdServer(transport, settings, credentials);
        Leases = new EtcdLeases(Server, time);
        Keys = new EtcdKeys(settings.KeyPrefix);
        Tokens = new EtcdRandomTokens();
        Host = host;
        var jitter = new EtcdRandomJitter();
        Conflicts = new EtcdConflicts(settings.MaxConflictAttempts, time, jitter);
        var watchLogger = loggerFactory.CreateLogger<EtcdWatches>();
        Watches = new EtcdWatches(Server, time, watchLogger);
        Grants = new EtcdGrants(Server, Leases, Keys, Conflicts);
        var declared = Declare(profile);
        Declaration = new ProviderDeclaration(Name, declared) { Profile = profile.Name };
        Services = CreateServices();
    }

    /// <summary>
    /// Gets the seam that sends the requests to etcd.
    /// </summary>
    internal EtcdServer Server { get; }

    /// <summary>
    /// Gets the lease layer over the seam.
    /// </summary>
    internal EtcdLeases Leases { get; }

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    internal EtcdKeys Keys { get; }

    /// <summary>
    /// Gets the loop that repeats an attempt that another writer's change stopped.
    /// </summary>
    internal EtcdConflicts Conflicts { get; }

    /// <summary>
    /// Gets the watches that record watches, subscriptions, the membership and election watches, and the waits for a
    /// session's end or a release read.
    /// </summary>
    internal EtcdWatches Watches { get; }

    /// <summary>
    /// Gets the keys of the grants of leases, semaphores and elections.
    /// </summary>
    internal EtcdGrants Grants { get; }

    /// <summary>
    /// Gets the transport whose client sends the requests, which the provider disposes.
    /// </summary>
    private EtcdTransport Transport { get; }

    /// <summary>
    /// Gets the profile that the probe checks the cluster against.
    /// </summary>
    private EtcdProfile Profile { get; }

    /// <summary>
    /// Gets the source of the tokens that name the probe's keys.
    /// </summary>
    private IEtcdTokens Tokens { get; }

    /// <summary>
    /// Gets the factory of the provider's loggers and the clock that it runs on.
    /// </summary>
    private EtcdHostServices Host { get; }

    /// <summary>
    /// Gets the primitive services by the interface that each implements.
    /// </summary>
    private FrozenDictionary<Type, object> Services { get; }

    /// <inheritdoc />
    public ProviderDeclaration Declaration { get; }

    /// <summary>
    /// Returns what the provider declares for every primitive, each of which it serves.
    /// </summary>
    /// <param name="profile">The profile whose consistency the provider declares.</param>
    /// <returns>Each of <see cref="Primitives.All"/>, in order.</returns>
    /// <exception cref="ArgumentNullException">The profile is null.</exception>
    internal static ImmutableArray<PrimitiveSupport> Declare(EtcdProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        return [.. Primitives.All.Select(primitive => Declare(primitive, profile))];
    }

    /// <summary>
    /// Describes one primitive: the guarantees that the provider declares for it.
    /// </summary>
    /// <param name="primitive">The primitive.</param>
    /// <param name="profile">The profile whose consistency the provider declares.</param>
    /// <returns>The support of the primitive.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The primitive is none of <see cref="Primitives.All"/>.</exception>
    // ADR-1047 rule 8, ADR-1048 rule 7, ADR-1049 rule 7, ADR-1050 rule 4 and ADR-1051 rule 10.
    private static PrimitiveSupport Declare(Primitive primitive, EtcdProfile profile)
    {
        if (
            primitive == Primitives.Record
            || primitive == Primitives.Occurrence
            || primitive == Primitives.Set
            || primitive == Primitives.Session
            || primitive == Primitives.Lease
            || primitive == Primitives.Semaphore
            || primitive == Primitives.Election
            || primitive == Primitives.Membership
            || primitive == Primitives.Claim
        )
        {
            return PrimitiveSupport.Supported(
                primitive,
                profile.Consistency,
                Guarantees.Durable,
                Guarantees.ServerClock
            );
        }

        if (primitive == Primitives.Transaction || primitive == Primitives.Counter)
        {
            return PrimitiveSupport.Supported(
                primitive,
                profile.Consistency,
                Guarantees.Durable,
                Guarantees.ServerClock,
                Guarantees.AtomicAcrossPartitions
            );
        }

        if (primitive == Primitives.Sequence)
        {
            return PrimitiveSupport.Supported(primitive, profile.Consistency, Guarantees.Durable);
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

        throw new ArgumentOutOfRangeException(
            nameof(primitive),
            primitive,
            "The etcd provider has no declaration for the primitive."
        );
    }

    /// <inheritdoc />
    public object? GetPrimitiveService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);

        return Services.GetValueOrDefault(serviceType);
    }

    /// <summary>
    /// Creates the primitive services over the provider's seam, lease layer and key encoding.
    /// </summary>
    /// <returns>The services by the interface that each implements.</returns>
    private FrozenDictionary<Type, object> CreateServices()
    {
        var turnLogger = Host.LoggerFactory.CreateLogger<EtcdTurns>();
        var turns = new EtcdTurns(Server, Leases, Conflicts, Tokens, Host.Time, turnLogger);
        var store = new EtcdTallyStore(Server, Leases, Conflicts, turns);
        var maxRequestBytes = Server.Settings.MaxRequestBytes;
        var counters = new EtcdTallies(store, Keys, EtcdCounterService.Kind, maxRequestBytes);
        var sequences = new EtcdTallies(store, Keys, EtcdSequenceService.Kind, maxRequestBytes);
        var sessionLogger = Host.LoggerFactory.CreateLogger<EtcdSessionService>();

        var services = new Dictionary<Type, object>
        {
            [typeof(IRecordService)] = new EtcdRecordService(Server, Leases, Keys),
            [typeof(IRecordWatchService)] = new EtcdRecordWatchService(Keys, Watches),
            [typeof(ITransactionService)] = new EtcdTransactionService(Server, Leases, Keys),
            [typeof(IOccurrenceService)] = new EtcdOccurrenceService(Server, Leases, Keys),
            [typeof(ISetService)] = new EtcdSetService(Server, Leases, Keys, Conflicts),
            [typeof(ICounterService)] = new EtcdCounterService(Server, Keys, counters),
            [typeof(ISequenceService)] = new EtcdSequenceService(sequences),
            [typeof(ISessionService)] = new EtcdSessionService(
                Server,
                Leases,
                Keys,
                Watches,
                sessionLogger
            ),
            [typeof(ILeaseService)] = new EtcdLeaseService(Grants, Keys, Tokens, Watches),
            [typeof(ISemaphoreService)] = new EtcdSemaphoreService(Grants, Keys, Tokens, Watches),
            [typeof(IElectionService)] = new EtcdElectionService(Grants, Keys, Tokens, Watches),
            [typeof(IMembershipService)] = new EtcdMembershipService(
                Server,
                Keys,
                Conflicts,
                Watches
            ),
            [typeof(IClaimService)] = new EtcdClaimService(Server, Leases, Keys),
            [typeof(INotificationService)] = new EtcdNotificationService(Server, Keys, Watches),
        };

        return services.ToFrozenDictionary();
    }

    /// <inheritdoc />
    public async ValueTask ProbeAsync(CancellationToken cancellationToken)
    {
        await new EtcdProbe(Server, Leases, Keys, Profile, Tokens)
            .RunAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        Dispose();

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Server.Dispose();
        Transport.Dispose();
    }
}
