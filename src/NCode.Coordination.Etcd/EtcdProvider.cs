// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Frozen;
using System.Collections.Immutable;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Records;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Transactions;

namespace NCode.Coordination.Etcd;

/// <summary>
/// The provider that keeps primitives in etcd, through its JSON gateway. It serves records and transactions, and
/// declares every other primitive unsupported until the story of the primitive lands.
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
    /// Returns what the provider declares for every primitive: records and transactions are supported, and each other
    /// primitive is unsupported until its story lands.
    /// </summary>
    /// <param name="profile">The profile whose consistency the supported primitives declare.</param>
    /// <returns>Each of <see cref="Primitives.All"/>, in order.</returns>
    /// <exception cref="ArgumentNullException">The profile is null.</exception>
    internal static ImmutableArray<PrimitiveSupport> Declare(EtcdProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        return [.. Primitives.All.Select(primitive => Declare(primitive, profile))];
    }

    /// <summary>
    /// Returns what the provider declares for one primitive.
    /// </summary>
    /// <param name="primitive">The primitive to declare.</param>
    /// <param name="profile">The profile whose consistency a supported primitive declares.</param>
    /// <returns>
    /// The primitive supported with the guarantees etcd gives, or unsupported with <see cref="NotBuiltReason"/>.
    /// </returns>
    // ADR-1047 rule 8 and ADR-1049 rule 7.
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
