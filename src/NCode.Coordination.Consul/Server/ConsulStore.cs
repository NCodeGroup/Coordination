// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Server;

/// <summary>
/// What the services of the primitives share: the seam to Consul, the key encoding, the expiry index, the clock of the
/// deadlines and the loop that repeats an attempt; and the sending of their transactions, whose checks come first.
/// </summary>
// ADR-1040 rules 2 to 4.
internal sealed class ConsulStore
{
    /// <summary>
    /// What a send of a transaction returns when Consul applied it, in place of a failed check's position.
    /// </summary>
    public const int Applied = -1;

    /// <summary>
    /// The message of the failure of a transaction whose write Consul refused after each of its checks passed.
    /// </summary>
    public const string RefusedMessage =
        "Consul refused a write of the transaction after each of its checks passed, so the transaction wrote nothing.";

    /// <summary>
    /// Gets the seam that sends the requests to Consul.
    /// </summary>
    public required ConsulServer Server { get; init; }

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    public required ConsulKeys Keys { get; init; }

    /// <summary>
    /// Gets the index that records the expiry of the keys that carry a deadline.
    /// </summary>
    public required ConsulExpiryIndex Expiry { get; init; }

    /// <summary>
    /// Gets the clock that the deadlines are measured on.
    /// </summary>
    public required TimeProvider Time { get; init; }

    /// <summary>
    /// Gets the loop that repeats an attempt that another writer's change stopped.
    /// </summary>
    public required ConsulConflicts Conflicts { get; init; }

    /// <summary>
    /// Sends a transaction whose first operations are its checks, and finds which check failed when Consul rolled it
    /// back.
    /// </summary>
    /// <param name="operations">The operations: the checks first, then the writes.</param>
    /// <param name="checks">The number of checks at the start of the operations.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>
    /// -1 when Consul applied the transaction, or else the position of the first check that failed.
    /// </returns>
    /// <exception cref="ArgumentNullException">The operations are null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The number of checks is negative.</exception>
    /// <exception cref="CoordinationException">
    /// The request failed, or Consul refused a write after each check passed: <c>access-denied</c> when the token may
    /// not read the write's key, and <c>unavailable</c> otherwise, each with nothing written.
    /// </exception>
    public async ValueTask<int> TransactAsync(
        IReadOnlyList<ConsulTxnKv> operations,
        int checks,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentOutOfRangeException.ThrowIfNegative(checks);

        var outcome = await Server
            .TransactAsync(operations, cancellationToken)
            .ConfigureAwait(false);
        if (outcome.Applied)
        {
            return Applied;
        }

        var failed = outcome.FirstFailedIndex();
        if (failed >= 0 && failed < checks)
        {
            return failed;
        }

        if (failed >= checks && failed < operations.Count && operations[failed].Key is { } path)
        {
            // Only a write failed, after each check before it passed. A read of its key with the same token fails as
            // access-denied when the token may not touch the key, which is how Consul refuses such a write.
            var read = new ConsulRead();
            await Server.ReadAsync(path, read, cancellationToken).ConfigureAwait(false);
        }

        throw new CoordinationException(
            CoordinationErrorCodes.Unavailable,
            outcomeUnknown: false,
            RefusedMessage
        );
    }
}
