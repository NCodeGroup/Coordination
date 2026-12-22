// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Ownership;

/// <summary>
/// Reads the grants that the keys of leases and semaphore slots hold: a grant's fencing token is the index at which
/// Consul created its key, and its owner token is in the key's value.
/// </summary>
// ADR-1013 rule 3 and ADR-1042 rule 4.
internal static class ConsulGrants
{
    /// <summary>
    /// The message of the failure when Consul applies a grant and names no index for its key.
    /// </summary>
    public const string NoIndexMessage =
        "Consul applied the grant but named no index at which it created the grant's key, so its fencing token is unknown.";

    /// <summary>
    /// Returns the fencing token of a grant whose key a transaction created.
    /// </summary>
    /// <param name="createIndex">The index at which Consul created the key, which its answer gave.</param>
    /// <returns>The fencing token.</returns>
    /// <exception cref="CoordinationException">
    /// The index is 0, which Consul gives for none, or above the largest fencing token: <c>unavailable</c>, with the
    /// outcome unknown, since the grant was applied.
    /// </exception>
    public static FencingToken CreatedAt(ulong createIndex)
    {
        if (createIndex is 0 or > long.MaxValue)
        {
            throw new CoordinationException(
                CoordinationErrorCodes.Unavailable,
                outcomeUnknown: true,
                NoIndexMessage
            );
        }

        return new FencingToken((long)createIndex);
    }

    /// <summary>
    /// Reads the grant that a key holds: the index at which Consul created the key, as its fencing token, and the
    /// owner token in its value.
    /// </summary>
    /// <param name="stored">The key as a read found it.</param>
    /// <returns>The grant's fencing token and owner token.</returns>
    /// <exception cref="ArgumentNullException">The key is null.</exception>
    /// <exception cref="CoordinationException">
    /// The key's value isn't one the provider wrote, or Consul gave no index at which it created the key, with code
    /// <c>unavailable</c> and the outcome known.
    /// </exception>
    public static (FencingToken Token, OwnerToken Owner) ReadGrant(ConsulKvEntry stored)
    {
        ArgumentNullException.ThrowIfNull(stored);

        var owner = ConsulStates.ReadOwner(stored.Value);
        if (stored.CreateIndex is 0 or > long.MaxValue)
        {
            throw ConsulStates.Unreadable(null);
        }

        var token = new FencingToken((long)stored.CreateIndex);

        return (token, owner);
    }

    /// <summary>
    /// Returns whether a key, as a read found it, still holds a grant: Consul created it at the grant's fencing token
    /// and it holds the grant's owner token.
    /// </summary>
    /// <param name="stored">The key as a read found it.</param>
    /// <param name="token">The grant's fencing token.</param>
    /// <param name="owner">The grant's owner token.</param>
    /// <returns>True when the key holds the grant; otherwise false.</returns>
    /// <exception cref="ArgumentNullException">The key, the fencing token or the owner token is null.</exception>
    /// <exception cref="CoordinationException">
    /// The key was created at the grant's fencing token, but its value isn't one the provider wrote, with code
    /// <c>unavailable</c> and the outcome known.
    /// </exception>
    public static bool Holds(ConsulKvEntry stored, FencingToken token, OwnerToken owner)
    {
        ArgumentNullException.ThrowIfNull(stored);
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(owner);

        if (stored.CreateIndex != (ulong)token.Value)
        {
            return false;
        }

        var holder = ConsulStates.ReadOwner(stored.Value);

        return holder.Equals(owner);
    }
}
