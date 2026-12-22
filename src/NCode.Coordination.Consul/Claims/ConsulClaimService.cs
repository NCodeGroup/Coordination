// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Values;

namespace NCode.Coordination.Consul.Claims;

/// <summary>
/// The claims of the Consul provider: each claim is one key under the name, for the window's start, whose flags hold
/// its deadline, which every read honors.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <exception cref="ArgumentNullException">The store is null.</exception>
// ADR-1013 rule 7, ADR-1015 rule 3, ADR-1040 rule 4 and ADR-1042 rule 9.
internal sealed class ConsulClaimService(ConsulStore store) : IClaimService
{
    /// <summary>
    /// Gets what the services of the primitives share.
    /// </summary>
    private ConsulStore Store { get; } = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    private ConsulKeys Keys => Store.Keys;

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one transaction that creates the window's key under the name, named by the window's start in
    /// Unix milliseconds, only when it is absent, with the time to live's deadline, its expiry entry and the keyspace's
    /// registration. When the key exists, a consistent read decides: a key before its deadline is taken, and one past
    /// it is replaced in a transaction that holds only while the key is as the read found it.
    /// </remarks>
    public async ValueTask<ClaimStatus> TryClaimAsync(
        CoordinationKey name,
        TimeWindow window,
        TimeToLive timeToLive,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(timeToLive);
        ConsulCall.Check(options, cancellationToken);

        var start = window.Start.ToUnixTimeMilliseconds();
        var windowName = start.ToString(CultureInfo.InvariantCulture);
        var keyspacePath = Keys.ForKeyspace(name.Keyspace);
        var path = Keys.ForOwnKey(name, ConsulKeys.Claims, windowName);
        var value = ConsulStates.WriteKey(name);
        var write = new ConsulExpiringWrite
        {
            KeyspacePath = keyspacePath,
            Path = path,
            Value = value,
            TimeToLive = timeToLive,
        };

        var created = await Store
            .CreateExpiringAsync(write, cancellationToken)
            .ConfigureAwait(false);

        return created ? ClaimStatus.Claimed : ClaimStatus.Taken;
    }
}
