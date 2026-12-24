// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tallies;
using NCode.Coordination.Consul.Values;

namespace NCode.Coordination.Consul.Counters;

/// <summary>
/// The counters of the Consul provider: each is one key that holds its count, whose flags hold the deadline of the
/// increment that created it.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <param name="tallies">The front end that groups the increments of the provider's calls.</param>
/// <exception cref="ArgumentNullException">The store or the front end is null.</exception>
// ADR-1015 rule 4, ADR-1040 rules 2 to 4 and 7, ADR-1041 rules 6 and 7, and ADR-1064 rule 1.
internal class ConsulCounterService(
    ConsulStore store,
    ConsulTallies<CounterIncrement[], CounterBatchResult> tallies
) : ICounterService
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
    public const string OverflowMessage = ConsulCounterRunner.OverflowMessage;

    /// <summary>
    /// The limit of an increment that has none: no count passes it, since a sum past it fails as an overflow first.
    /// </summary>
    private const long NoLimit = long.MaxValue;

    /// <summary>
    /// Gets the message that refuses a batch with too few or too many increments.
    /// </summary>
    public static string BatchSizeMessage { get; } =
        string.Create(
            CultureInfo.InvariantCulture,
            $"A batch has 1 to {CoordinationLimits.MaxBatchIncrements} increments."
        );

    /// <summary>
    /// Gets what the services of the primitives share.
    /// </summary>
    private ConsulStore Store { get; } = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>
    /// Gets the seam that sends the requests to Consul.
    /// </summary>
    private ConsulServer Server => Store.Server;

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    private ConsulKeys Keys => Store.Keys;

    /// <summary>
    /// Gets the clock that the deadlines are measured on.
    /// </summary>
    private TimeProvider Time => Store.Time;

    /// <summary>
    /// Gets the front end that groups the increments of the provider's calls.
    /// </summary>
    private ConsulTallies<CounterIncrement[], CounterBatchResult> Tallies { get; } =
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
        ConsulCall.Check(options, cancellationToken);

        var increment = new CounterIncrement(key, amount, NoLimit, timeToLive);
        CounterIncrement[] batch = [increment];
        var result = await AddAsync(batch, cancellationToken).ConfigureAwait(false);

        return result.Counts[0];
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one consistent read of the counter's key, and a counter without a key, or whose key is past
    /// its deadline, counts 0.
    /// </remarks>
    public async ValueTask<long> ReadAsync(
        CoordinationKey key,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ConsulCall.Check(options, cancellationToken);

        var path = Keys.ForKey(key, ConsulKeys.Counters);
        var now = ConsulDeadline.Now(Time);
        var read = new ConsulRead { Consistent = true };
        var found = await Server.ReadAsync(path, read, cancellationToken).ConfigureAwait(false);
        var stored = ConsulStore.LiveOf(found.First, now);

        return ConsulStates.CountOf(stored);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one delete of the counter's key, which succeeds when none exists; the sweep deletes the key's
    /// expiry entry.
    /// </remarks>
    public async ValueTask ResetAsync(
        CoordinationKey key,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ConsulCall.Check(options, cancellationToken);

        var path = Keys.ForKey(key, ConsulKeys.Counters);

        await Server.DeleteAsync(path, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation shares a transaction with the calls of this provider that write counters at the same time: it
    /// reads every counter, decides each call in order exactly as the in-process service does, and writes the changed
    /// counters in one transaction that holds only while no counter changed, and repeats while one did. A sum past
    /// <see cref="long.MaxValue"/> fails as <c>limit-exceeded</c>, not applied.
    /// </remarks>
    public async ValueTask<CounterBatchResult> IncrementBatchAsync(
        IReadOnlyList<CounterIncrement> increments,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        var batch = ValidateBatch(increments);
        ConsulCall.Check(options, cancellationToken);

        return await AddAsync(batch, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<CounterBatchResult> AddAsync(
        CounterIncrement[] batch,
        CancellationToken cancellationToken
    )
    {
        var targets = TargetsOf(batch);

        return await Tallies.AddAsync(batch, targets, cancellationToken).ConfigureAwait(false);
    }

    private ConsulTallyTarget[] TargetsOf(CounterIncrement[] batch)
    {
        var targets = new List<ConsulTallyTarget>(batch.Length);
        var seen = new HashSet<CoordinationKey>();
        foreach (var increment in batch)
        {
            if (seen.Add(increment.Key))
            {
                var path = Keys.ForKey(increment.Key, ConsulKeys.Counters);
                var target = new ConsulTallyTarget(increment.Key, path);
                targets.Add(target);
            }
        }

        return targets.ToArray();
    }

    /// <summary>
    /// Checks that a batch has a valid number of increments, that none is null, and that every one is in one keyspace.
    /// </summary>
    /// <param name="increments">The increments of the batch.</param>
    /// <returns>A copy of the increments.</returns>
    /// <exception cref="ArgumentNullException">The increments are null.</exception>
    /// <exception cref="ArgumentException">
    /// The batch has too few or too many increments, holds a null one, or spans keyspaces.
    /// </exception>
    private static CounterIncrement[] ValidateBatch(IReadOnlyList<CounterIncrement> increments)
    {
        ArgumentNullException.ThrowIfNull(increments);

        if (increments.Count < 1 || increments.Count > CoordinationLimits.MaxBatchIncrements)
        {
            throw new ArgumentException(BatchSizeMessage, nameof(increments));
        }

        var batch = new CounterIncrement[increments.Count];

        Keyspace? keyspace = null;
        for (var position = 0; position < batch.Length; position++)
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

            batch[position] = increment;
        }

        return batch;
    }
}
