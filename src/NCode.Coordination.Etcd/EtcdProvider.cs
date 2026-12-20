// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Server;

namespace NCode.Coordination.Etcd;

/// <summary>
/// The provider that keeps primitives in etcd, through its JSON gateway. It declares every primitive unsupported until
/// the story of the primitive lands.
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
        var declared = Declare();
        Declaration = new ProviderDeclaration(Name, declared) { Profile = profile.Name };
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

    /// <inheritdoc />
    public ProviderDeclaration Declaration { get; }

    /// <summary>
    /// Returns what the provider declares for every primitive: nothing is built yet, so each is unsupported.
    /// </summary>
    /// <returns>Each of <see cref="Primitives.All"/>, unsupported with <see cref="NotBuiltReason"/>.</returns>
    internal static ImmutableArray<PrimitiveSupport> Declare() =>
        [
            .. Primitives.All.Select(primitive =>
                PrimitiveSupport.Unsupported(primitive, NotBuiltReason)
            ),
        ];

    /// <inheritdoc />
    public object? GetPrimitiveService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);

        return null;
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
