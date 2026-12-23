// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tallies;
using NCode.Coordination.Etcd.Values;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Counters;

/// <summary>
/// The counters of the etcd provider: each is one key that holds its count, attached to a lease that lasts the time to
/// live of the increment that created it.
/// </summary>
/// <param name="server">The seam to etcd.</param>
/// <param name="keys">The key encoding under the provider's prefix.</param>
/// <param name="tallies">The counts of the counters, which every increment goes through.</param>
/// <exception cref="ArgumentNullException">The server, the keys or the tallies are null.</exception>
// ADR-1015 rule 4, ADR-1048 rule 7, ADR-1049 rule 8 and ADR-1060.
internal class EtcdCounterService(EtcdServer server, EtcdKeys keys, EtcdTallies tallies)
    : ICounterService
{
    /// <summary>
    /// The message that refuses a batch holding a null increment.
    /// </summary>
    public const string NullIncrementMessage = "A batch holds no null increment.";

    /// <summary>
    /// The message that refuses a batch whose increments are in more than one keyspace.
    /// </summary>
    public const string OneKeyspaceMessage = "Every increment of a batch is in one keyspace.";

    /// <summary>
    /// The message of the failure when a sum would pass the largest count.
    /// </summary>
    public const string OverflowMessage = "The counter would pass the largest count.";

    /// <summary>
    /// Gets the kind of the counters' tallies.
    /// </summary>
    public static EtcdTallyKind Kind { get; } = new(EtcdKeys.Counters, OverflowMessage);

    /// <summary>
    /// Gets the message that refuses a batch with too few or too many increments.
    /// </summary>
    public static string BatchSizeMessage { get; } =
        $"A batch has 1 to {CoordinationLimits.MaxBatchIncrements} increments.";

    /// <summary>
    /// Gets the seam to etcd.
    /// </summary>
    private EtcdServer Server { get; } = server ?? throw new ArgumentNullException(nameof(server));

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    private EtcdKeys Keys { get; } = keys ?? throw new ArgumentNullException(nameof(keys));

    /// <summary>
    /// Gets the counts of the counters, which every increment goes through.
    /// </summary>
    private EtcdTallies Tallies { get; } =
        tallies ?? throw new ArgumentNullException(nameof(tallies));

    /// <inheritdoc />
    /// <remarks>
    /// The operation is a batch of one increment, which has no limit that stops it.
    /// </remarks>
    public async ValueTask<long> IncrementAsync(
        CoordinationKey key,
        long amount,
        TimeToLive timeToLive,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(timeToLive);
        ArgumentOutOfRangeException.ThrowIfLessThan(amount, 1);
        EtcdCall.Check(options, cancellationToken);

        EtcdTallyStep[] steps = [new EtcdTallyStep(key, amount, long.MaxValue, timeToLive)];
        var result = await Tallies.AddAsync(steps, cancellationToken).ConfigureAwait(false);

        return result.Counts[0];
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one range of the counter's key, and a counter without a key counts 0.
    /// </remarks>
    public async ValueTask<long> ReadAsync(
        CoordinationKey key,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        EtcdCall.Check(options, cancellationToken);

        var name = Keys.ForKey(key, EtcdKeys.Counters);
        var request = new EtcdRangeRequest { Key = name };
        var range = await Server.RangeAsync(request, cancellationToken).ConfigureAwait(false);

        return range.Kvs.Length > 0 ? EtcdStates.Read(range.Kvs[0].Value).Count : 0;
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one delete of the counter's key, which succeeds when none exists.
    /// </remarks>
    public async ValueTask ResetAsync(
        CoordinationKey key,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        EtcdCall.Check(options, cancellationToken);

        var name = Keys.ForKey(key, EtcdKeys.Counters);
        var request = new EtcdDeleteRangeRequest { Key = name };

        await Server.DeleteRangeAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation decides the batch here exactly as the in-process service does, and writes the changed counters in
    /// one transaction that holds only while no other writer changed a counter, and repeats while one did. The calls of
    /// this service that share a counter go together in one transaction, each atomic on its own. A sum past
    /// <see cref="long.MaxValue"/> fails as <c>limit-exceeded</c>, not applied.
    /// </remarks>
    public async ValueTask<CounterBatchResult> IncrementBatchAsync(
        IReadOnlyList<CounterIncrement> increments,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        var steps = StepsOf(increments);
        EtcdCall.Check(options, cancellationToken);

        return await Tallies.AddAsync(steps, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Checks that a batch has a valid number of increments, that none is null, and that every one is in one keyspace.
    /// </summary>
    /// <param name="increments">The increments of the batch.</param>
    /// <returns>The step of each increment, in order.</returns>
    /// <exception cref="ArgumentNullException">The increments are null.</exception>
    /// <exception cref="ArgumentException">
    /// The batch has too few or too many increments, holds a null one, or spans keyspaces.
    /// </exception>
    private static EtcdTallyStep[] StepsOf(IReadOnlyList<CounterIncrement> increments)
    {
        ArgumentNullException.ThrowIfNull(increments);

        if (increments.Count < 1 || increments.Count > CoordinationLimits.MaxBatchIncrements)
        {
            throw new ArgumentException(BatchSizeMessage, nameof(increments));
        }

        var steps = new EtcdTallyStep[increments.Count];

        Keyspace? keyspace = null;
        for (var position = 0; position < steps.Length; position++)
        {
            var increment = increments[position];
            if (increment is null)
            {
                throw new ArgumentException(NullIncrementMessage, nameof(increments));
            }

            keyspace ??= increment.Key.Keyspace;
            if (increment.Key.Keyspace != keyspace)
            {
                throw new ArgumentException(OneKeyspaceMessage, nameof(increments));
            }

            steps[position] = new EtcdTallyStep(
                increment.Key,
                increment.Amount,
                increment.Limit,
                increment.TimeToLive
            );
        }

        return steps;
    }
}
