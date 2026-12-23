// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Ownership;

/// <summary>
/// The outcome of an acquire of a grant of one key: acquired, with the grant's fencing token and owner token and, when
/// the grant's session already held the key, the key; held by another grant; or the session ended.
/// </summary>
// ADR-1013 rules 3 and 4, and ADR-1042 rules 4 and 5.
internal sealed class ConsulGrantOutcome
{
    /// <summary>
    /// Gets the outcome of an acquire of a key that another grant holds.
    /// </summary>
    public static ConsulGrantOutcome Held { get; } = new(LeaseAcquireStatus.Held, null, null);

    /// <summary>
    /// Gets the outcome of an acquire whose session has ended.
    /// </summary>
    public static ConsulGrantOutcome SessionEnded { get; } =
        new(LeaseAcquireStatus.SessionEnded, null, null);

    /// <summary>
    /// Creates an outcome.
    /// </summary>
    /// <param name="status">The status of the acquire.</param>
    /// <param name="grant">The grant's fencing token and owner token, or null when it wasn't acquired.</param>
    /// <param name="holder">The key that the grant's session already held, or null for none.</param>
    // A classic constructor, since a primary one can't be private: only Held, SessionEnded, Created and Holding build
    // an outcome, so its tokens always come from the grant that they give it.
    private ConsulGrantOutcome(
        LeaseAcquireStatus status,
        (FencingToken Token, OwnerToken Owner)? grant,
        ConsulKvEntry? holder
    )
    {
        Status = status;
        Token = grant?.Token;
        Owner = grant?.Owner;
        Holder = holder;
    }

    /// <summary>
    /// Gets the status of the acquire.
    /// </summary>
    public LeaseAcquireStatus Status { get; }

    /// <summary>
    /// Gets the fencing token of the grant acquired, or null when it wasn't acquired.
    /// </summary>
    public FencingToken? Token { get; }

    /// <summary>
    /// Gets the owner token of the grant acquired, or null when it wasn't acquired.
    /// </summary>
    public OwnerToken? Owner { get; }

    /// <summary>
    /// Gets the key that the grant's session already held, whose grant the acquire returns, or null for a grant that
    /// the acquire created or didn't acquire.
    /// </summary>
    public ConsulKvEntry? Holder { get; }

    /// <summary>
    /// Creates the outcome of an acquire that created the grant's key.
    /// </summary>
    /// <param name="token">The fencing token, the index at which Consul created the key.</param>
    /// <param name="owner">The owner token that the key holds.</param>
    /// <returns>The acquired outcome.</returns>
    /// <exception cref="ArgumentNullException">The fencing token or the owner token is null.</exception>
    public static ConsulGrantOutcome Created(FencingToken token, OwnerToken owner)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(owner);

        return new ConsulGrantOutcome(LeaseAcquireStatus.Acquired, (token, owner), null);
    }

    /// <summary>
    /// Creates the outcome of an acquire whose session already held the grant's key, which returns the grant that the
    /// key holds.
    /// </summary>
    /// <param name="holder">The key as a read found it.</param>
    /// <returns>The acquired outcome, with the key's fencing token and owner token.</returns>
    /// <exception cref="ArgumentNullException">The key is null.</exception>
    /// <exception cref="CoordinationException">
    /// The key's value isn't one the provider wrote, or Consul gave no index at which it created the key, with code
    /// <c>unavailable</c> and the outcome known.
    /// </exception>
    public static ConsulGrantOutcome Holding(ConsulKvEntry holder)
    {
        ArgumentNullException.ThrowIfNull(holder);

        var grant = ConsulGrants.ReadGrant(holder);

        return new ConsulGrantOutcome(LeaseAcquireStatus.Acquired, grant, holder);
    }
}
