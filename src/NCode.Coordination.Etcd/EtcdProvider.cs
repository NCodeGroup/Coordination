// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Frozen;
using System.Collections.Immutable;
using NCode.Coordination.Etcd.Claims;
using NCode.Coordination.Etcd.Counters;
using NCode.Coordination.Etcd.Elections;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Membership;
using NCode.Coordination.Etcd.Occurrences;
using NCode.Coordination.Etcd.Ownership;
using NCode.Coordination.Etcd.Records;
using NCode.Coordination.Etcd.Sequences;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Sessions;
using NCode.Coordination.Etcd.Sets;
using NCode.Coordination.Etcd.Transactions;

namespace NCode.Coordination.Etcd;

/// <summary>
/// The provider that keeps primitives in etcd, through its JSON gateway. It serves every primitive but record watches
/// and notifications, which it declares unsupported until the story of the primitive lands.
/// </summary>
// ADR-1046 rule 1.
internal sealed class EtcdProvider : ICoordinationProvider, IAsyncDisposable, IDisposable
{
    /// <summary>
    /// The name that the provider declares.
    /// </summary>
    internal const string Name = "etcd";

    /// <summary>
    /// The reason that the provider gives for every primitive it declares unsupported.
    /// </summary>
    internal const string NotBuiltReason =
        "The etcd provider doesn't serve this primitive yet: its story under https://github.com/NCodeGroup/Coordination/issues/35 hasn't landed.";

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
    /// <param name="time">The clock that the lease layer measures its leases on.</param>
    /// <exception cref="ArgumentNullException">
    /// The transport, the profile, the settings or the clock is null.
    /// </exception>
    public EtcdProvider(
        EtcdTransport transport,
        EtcdProfile profile,
        EtcdSettings settings,
        EtcdCredentials? credentials,
        TimeProvider time
    )
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(time);

        Transport = transport;
        Profile = profile;
        Server = new EtcdServer(transport, settings, credentials);
        Leases = new EtcdLeases(Server, time);
        Keys = new EtcdKeys(settings.KeyPrefix);
        Tokens = new EtcdRandomTokens();
        var jitter = new EtcdRandomJitter();
        Conflicts = new EtcdConflicts(settings.MaxConflictAttempts, time, jitter);
        Polling = new EtcdPolling(time);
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
    /// Gets the reads that the waits and watches repeat.
    /// </summary>
    internal EtcdPolling Polling { get; }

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
    /// Gets the primitive services by the interface that each implements.
    /// </summary>
    private FrozenDictionary<Type, object> Services { get; }

    /// <inheritdoc />
    public ProviderDeclaration Declaration { get; }

    /// <summary>
    /// Returns what the provider declares for every primitive: the primitives it serves with the profile's guarantees,
    /// and the others unsupported.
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
    /// Describes one primitive: the guarantees of a primitive the provider serves, or the reason it doesn't.
    /// </summary>
    /// <param name="primitive">The primitive.</param>
    /// <param name="profile">The profile whose consistency the provider declares.</param>
    /// <returns>The support of the primitive.</returns>
    // ADR-1047 rule 8, ADR-1048 rule 7 and ADR-1049 rule 7.
    private static PrimitiveSupport Declare(Primitive primitive, EtcdProfile profile)
    {
        if (primitive == Primitives.Record)
        {
            return PrimitiveSupport.Supported(
                primitive,
                profile.Consistency,
                Guarantees.Durable,
                Guarantees.ServerClock
            );
        }

        if (primitive == Primitives.Transaction)
        {
            return PrimitiveSupport.Supported(
                primitive,
                profile.Consistency,
                Guarantees.Durable,
                Guarantees.ServerClock,
                Guarantees.AtomicAcrossPartitions
            );
        }

        if (primitive == Primitives.Occurrence)
        {
            return PrimitiveSupport.Supported(
                primitive,
                profile.Consistency,
                Guarantees.Durable,
                Guarantees.ServerClock
            );
        }

        if (primitive == Primitives.Set)
        {
            return PrimitiveSupport.Supported(
                primitive,
                profile.Consistency,
                Guarantees.Durable,
                Guarantees.ServerClock
            );
        }

        if (primitive == Primitives.Counter)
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

        if (primitive == Primitives.Session)
        {
            return PrimitiveSupport.Supported(
                primitive,
                profile.Consistency,
                Guarantees.Durable,
                Guarantees.ServerClock
            );
        }

        if (primitive == Primitives.Lease)
        {
            return PrimitiveSupport.Supported(
                primitive,
                profile.Consistency,
                Guarantees.Durable,
                Guarantees.ServerClock
            );
        }

        if (primitive == Primitives.Semaphore)
        {
            return PrimitiveSupport.Supported(
                primitive,
                profile.Consistency,
                Guarantees.Durable,
                Guarantees.ServerClock
            );
        }

        if (primitive == Primitives.Election)
        {
            return PrimitiveSupport.Supported(
                primitive,
                profile.Consistency,
                Guarantees.Durable,
                Guarantees.ServerClock
            );
        }

        if (primitive == Primitives.Membership)
        {
            return PrimitiveSupport.Supported(
                primitive,
                profile.Consistency,
                Guarantees.Durable,
                Guarantees.ServerClock
            );
        }

        if (primitive == Primitives.Claim)
        {
            return PrimitiveSupport.Supported(
                primitive,
                profile.Consistency,
                Guarantees.Durable,
                Guarantees.ServerClock
            );
        }

        return PrimitiveSupport.Unsupported(primitive, NotBuiltReason);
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
        var services = new Dictionary<Type, object>
        {
            [typeof(IRecordService)] = new EtcdRecordService(Server, Leases, Keys),
            [typeof(ITransactionService)] = new EtcdTransactionService(Server, Leases, Keys),
            [typeof(IOccurrenceService)] = new EtcdOccurrenceService(Server, Leases, Keys),
            [typeof(ISetService)] = new EtcdSetService(Server, Leases, Keys, Conflicts),
            [typeof(ICounterService)] = new EtcdCounterService(Server, Leases, Keys, Conflicts),
            [typeof(ISequenceService)] = new EtcdSequenceService(Server, Keys, Conflicts),
            [typeof(ISessionService)] = new EtcdSessionService(Server, Leases, Keys, Polling),
            [typeof(ILeaseService)] = new EtcdLeaseService(Grants, Keys, Tokens, Polling),
            [typeof(ISemaphoreService)] = new EtcdSemaphoreService(Grants, Keys, Tokens, Polling),
            [typeof(IElectionService)] = new EtcdElectionService(Grants, Keys, Tokens, Polling),
            [typeof(IMembershipService)] = new EtcdMembershipService(
                Server,
                Keys,
                Conflicts,
                Polling
            ),
            [typeof(IClaimService)] = new EtcdClaimService(Server, Leases, Keys),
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
