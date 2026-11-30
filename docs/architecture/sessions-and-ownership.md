# Sessions and Ownership

Sessions, membership and the primitives that grant ownership: leases, semaphores, elections and claims, with their owner
and fencing tokens. It is one of the concept pages of the [architecture](../architecture.md).

## Sessions

A session is a node's liveness: a time to live the node keeps renewing, and everything bound to the session ends when
the session ends. `ISessionService` has four methods.

- `OpenAsync` opens a session in a keyspace with a time to live and returns a `SessionGrant`: its `Id`, a `SessionId`
  made of the keyspace and an opaque `Value` of 1 to 128 visible ASCII characters, and its `TimeToLive`, the one the
  provider granted, never shorter than the one requested. A provider rounds a time to live up to its server's unit and
  minimum, and refuses one above its server's maximum with the code `limit-exceeded`.
  [Expiry and time](expiry-and-time.md) explains time to live.
- `KeepAliveAsync` renews a session for its granted time to live and returns a `KeepAliveResult`: `Status`, and the
  `TimeToLive` the provider granted when the session was renewed.
- `CloseAsync` ends a session and everything bound to it. It is idempotent: closing a session that has ended succeeds.
- `WaitForEndAsync` completes when the session ends, by a close or by expiry, and at once when it has ended.

Memberships, leases, semaphore slots, leaderships and records can be bound to a session and end with it. A graceful
shutdown closes the session, which releases everything bound to it at once, so a successor does not wait for each item
to expire. A crash lets the session expire, which ends the same items when it does.

| Outcome | Meaning |
| --- | --- |
| `Renewed` | The session was renewed. |
| `Ended` | The session has ended. |

## Membership

Membership lists the live sessions of a group, with each node's identity, address and metadata. `IMembershipService`
has four methods. A group is a key (see [keys and keyspaces](keys-and-keyspaces.md)). A `Member` is its session, a node
id of 1 to 128 visible ASCII characters, an address of up to 256 characters that the provider stores as written, and
metadata of up to 64 entries, each a provider-prefixed name with a text value of up to 512 characters.

- `JoinAsync` adds a member to a group and returns a `MembershipJoinStatus`. A session that joins again replaces its own
  entry. The entry ends with the session.
- `LeaveAsync` removes a session's entry from a group. Leaving a group the session is not in succeeds.
- `ReadAsync` returns a `MembershipView`: the `Group`, the `Revision` of the view and its `Members`, in the provider's
  order.
- `WatchAsync` streams views. It yields the current view first, then each later view at a greater revision, possibly
  skipping some, since membership is state, not a log. [Notifications and watches](notifications-and-watches.md)
  explains watches.

| Outcome | Meaning |
| --- | --- |
| `Joined` | The member joined the group. |
| `NodeIdTaken` | Another live session holds the node id. |
| `SessionEnded` | The member's session has ended. |

## Grants, Owner Tokens and Fencing Tokens

Leases, semaphore slots and leaderships are granted ownership, and every grant carries the same two tokens and the same
terms.

- **Terms.** `LeaseTerms.ForSession(id)` binds a grant to a session, so it lives as its session does.
  `LeaseTerms.ForTimeToLive(ttl)` gives a grant a time to live that its holder renews. Terms hold a session or a time to
  live, never both. Renewing a session-bound grant is an argument error, since it has no time to live of its own.
- **Owner token.** An `OwnerToken` is 1 to 128 visible ASCII characters. It identifies the holder and is not a
  credential. It alone renews and releases the grant it came with, so a holder never releases a grant another holder
  took after its own expired. The holder keeps it.
- **Fencing token.** A `FencingToken` is a number, at least 1, greater than every earlier grant's of the resource and
  never reset. A pause can last past a grant's expiry, between a holder's check and its write, so no time bound
  prevents a stale write. A resource that takes writes from holders compares the token of each write with the greatest
  it has seen and accepts the write only with a token at least that great. A provider whose server cannot issue
  increasing tokens across a failover declares fencing only until the failover ([guarantees](guarantees.md)).

Acquisition never blocks. A caller that acquires and finds the resource held gets that outcome at once.

## Leases

A lease is exclusive ownership of a resource, proven by a fencing token. `ILeaseService` has four methods.

- `TryAcquireAsync` takes a resource key and `LeaseTerms` and returns a `LeaseAcquireResult`: `Status`, the `Grant` (a
  `LeaseGrant` of the `Resource`, `FencingToken`, `Owner` and `Terms`, or null when not acquired) and `IsAcquired`. A
  caller that acquires again with the session of a grant it already holds gets that grant.
- `RenewAsync` extends a grant made for a time to live by a new duration from when the server applies it, and returns
  whether the grant was renewed. It is false when the grant has ended.
- `ReleaseAsync` releases only the grant it is given, by its owner token, and returns whether the grant was released. It
  is false when the grant had already ended.
- `WaitForReleaseAsync` completes once the resource has no holder, and at once when it has none. Another caller may
  acquire the lease first.

Acquisition never waits: a lease another holder has returns `Held`. Waiting and fairness belong to the lock recipe (see
[recipes](recipes.md)).

| Outcome | Meaning |
| --- | --- |
| `Acquired` | The lease was acquired. |
| `Held` | Another holder has the lease. |
| `SessionEnded` | The session the lease was to be bound to has ended. |
