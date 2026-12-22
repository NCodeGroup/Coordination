// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Values;

namespace NCode.Coordination.Consul.Occurrences;

/// <summary>
/// The occurrences of the Consul provider: each is one key whose flags hold its deadline, which every read honors.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <exception cref="ArgumentNullException">The store is null.</exception>
// ADR-1015 rule 1, ADR-1040 rule 4 and ADR-1041 rules 6 and 7.
internal sealed class ConsulOccurrenceService(ConsulStore store) : IOccurrenceService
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
    /// The operation is one transaction that creates the key only when it is absent. When the key exists, a consistent
    /// read decides: a key before its deadline is a duplicate, and one past it is replaced in a transaction that holds
    /// only while the key is as the read found it. It fails closed: every failure throws.
    /// </remarks>
    public async ValueTask<OccurrenceStatus> TryRecordAsync(
        CoordinationKey key,
        TimeToLive timeToLive,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(timeToLive);
        ConsulCall.Check(options, cancellationToken);

        var keyspacePath = Keys.ForKeyspace(key.Keyspace);
        var path = Keys.ForKey(key, ConsulKeys.Occurrences);
        var value = ConsulStates.WriteKey(key);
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

        return created ? OccurrenceStatus.Recorded : OccurrenceStatus.Duplicate;
    }
}
