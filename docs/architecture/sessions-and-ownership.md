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
  it has seen and accepts the write only with a token at least that great. A fencing token is as strong as the
  provider's declared consistency. The RESP and PostgreSQL providers declare `consistency.linearizable-until-failover`,
  under which a failover can lose grants the old primary acknowledged, and a later grant can carry the token of a lost
  one. The `etcd-cluster` and `consul-cluster` profiles declare `consistency.linearizable-across-failover`, under
  which a later grant carries a greater token than every earlier grant's across a failover. The in-process provider
  declares `consistency.linearizable-within-process` ([guarantees](guarantees.md)).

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

## Semaphores

A semaphore lets up to a capacity of holders share a resource, and each slot is proven by a fencing token of its own.
`ISemaphoreService` has four methods, and its grants carry an owner token and a fencing token like any other grant.

- `TryAcquireAsync` takes a resource key, a capacity and `LeaseTerms` and returns a `SemaphoreAcquireResult`: `Status`,
  the `Grant` (a `SemaphoreGrant` of the `Resource`, the `Slot`, its `FencingToken`, `Owner` and `Terms`, or null when
  not acquired) and `IsAcquired`. The capacity is 1 to 1,024 and is named on every acquire. A grant's slot is an index
  from 0 to the capacity less one, and the fencing token is greater than every earlier grant's of that slot. A caller
  that acquires again with the session of a grant it already holds gets that grant back.
- `RenewAsync` extends a grant made for a time to live, as the lease service does, and returns whether the grant was
  renewed.
- `ReleaseAsync` releases only the grant it is given, by its owner token, and returns whether the grant was released.
- `WaitForReleaseAsync` completes once a slot is free, and at once when one is. Another caller may acquire the slot
  first.

Acquisition never waits: a semaphore whose slots are all held returns `Full`, and a caller that names a capacity other
than the one its current holders use gets `CapacityConflict` instead of a slot.

| Outcome | Meaning |
| --- | --- |
| `Acquired` | A slot was acquired. |
| `Full` | Every slot is held. |
| `CapacityConflict` | The current holders use another capacity. |
| `SessionEnded` | The session the slot was to be bound to has ended. |

## Elections

An election names one leader of a role at a time, and the leader's term is its fencing token. `IElectionService` has
five methods.

- `TryLeadAsync` takes a role key, a value of at most 65,536 bytes that followers read, such as the leader's address,
  and `LeaseTerms`, and returns an `ElectionResult`: `Status`, the `Leadership` (the `Leader` of the `Role`, its `Term`
  and `Value`, with the `Owner` token and the `Terms`, or null when not elected) and `IsElected`. The provider reads the
  value before the call completes, so the caller may reuse its buffer once it does. A caller that tries again with the
  session of the leadership it holds gets that leadership back.
- `RenewAsync` extends a leadership made for a time to live, as the lease service does, and returns whether the
  leadership was renewed.
- `ResignAsync` gives up only the leadership it is given, by its owner token, and returns whether the caller still led.
- `ReadAsync` returns an `ElectionView`: the `Role` and its `Leader`, or none when the role has no leader.
- `WatchAsync` streams views. It yields the current view first, then each later term or vacancy, possibly skipping some
  ([notifications and watches](notifications-and-watches.md)).

A leader that writes to a resource sends its term as the fencing token, and the resource accepts a write only with a
term at least the greatest it has seen. Leading never waits: a role another node leads returns `Led`.

| Outcome | Meaning |
| --- | --- |
| `Elected` | The caller was elected leader. |
| `Led` | Another node leads the role. |
| `SessionEnded` | The session the leadership was to be bound to has ended. |

## Claims

A claim lets one caller take a name for a time window, such as one node running each interval's pass. `IClaimService`
has one method, `TryClaimAsync`, which takes a name key, a `TimeWindow` and a time to live and returns a `ClaimStatus`.
The first caller for the name and window is told `Claimed`, and every other is told `Taken`. A name and a window have at
most one claim.

A claim is not a grant: it cannot be released and carries no owner token or fencing token, and it ends when its time to
live passes. The caller computes the time to live with `TimeWindow.TryCreateTimeToLive`, so the claim outlives the
window ([expiry and time](expiry-and-time.md)). The provider stores a claim under the name followed by the window's
segment.
When the provider cannot answer, the call throws instead of answering `Claimed`, so a caller never runs a pass it may
not own.

| Outcome | Meaning |
| --- | --- |
| `Claimed` | The caller is the first to claim the name in the window. |
| `Taken` | Another caller has claimed the name in the window. |

## A Node's Session

A node opens one session, joins its group with it, keeps it alive and closes it as it stops, and the hosting does that
for the host. The package [NCode.Coordination.Hosting](../../src/NCode.Coordination.Hosting/README.md) is added with
`AddCoordinationHosting`, with its options from the `Coordination:Host` section (`CoordinationHostOptions`), and it
refuses to start with options that are not valid.

The options name the cluster and the keyspace segments under it, the membership group (`members` by default), the node
id, the address and the metadata. They also set how the session is kept:

| Option | Default |
| --- | --- |
| Session time to live | 30 seconds |
| Keep-alive interval | 10 seconds |
| Drift allowance | 2 seconds |
| Retry delay | 2 seconds |
| Longest retry delay | 30 seconds |

Once the composition's requirements pass, the host opens a session without holding up its start and joins the group,
and it publishes the session only after it has joined, so the member of every published session is in the group. It
renews the session every keep-alive interval, and each renewal begins a holder's deadline that ends the drift allowance
before the time to live ([expiry and time](expiry-and-time.md)). When the session is lost, it opens a new one at once.
A failed open or join is tried again after the retry delay, which doubles with each failure in a row up to the longest
retry delay and is shortened at random, so the nodes of a cluster do not retry in step. When every hosted service has
stopped, the host closes the session, which releases everything bound to it.

`IHostSessionService` gives a feature the session:

- `State` is where the host's session stands.
- `Current` is the session the host holds, or none unless one is held and its `Ended` token is not cancelled.
- `WaitForSessionAsync` returns the current session or the next one the host opens, and throws once the host has
  stopped.

A `HostSession` has an `Id`, its `Member` and `Ended`, a token that is cancelled when the holder's deadline passes
without a renewal, when a renewal finds the session ended, and when the host stops. A feature binds its leases to the
session's id and stops using them when `Ended` is cancelled.

`RequireHostSession` makes the host's start fail when no binding keeps a session with the guarantee
`consistency.linearizable-until-failover` and membership, and the readiness check `AddCoordinationCheck`, named
`coordination` and tagged `ready`, reports the host not ready while it holds no session.

## Related Decisions

- [ADR-1004](../decisions/1004-a-node-holds-a-session-that-binds-its-leases-and-membership-and-every-lease-grant-carries-a-fencing-token.md): A node holds a session that binds its leases and membership, and every lease grant carries a fencing token
- [ADR-1008](../decisions/1008-expiry-is-a-duration-on-the-providers-declared-clock-and-an-instant-becomes-one-at-the-caller-with-an-allowance-for-skew.md): Expiry is a duration on the provider's declared clock, and an instant becomes one at the caller with an allowance for skew
- [ADR-1013](../decisions/1013-ownership-is-granted-with-a-fencing-token-and-an-owner-token-and-bound-to-a-session-or-a-time-to-live.md): Ownership is granted with a fencing token and an owner token, and bound to a session or a time to live
- [ADR-1018](../decisions/1018-a-holders-local-deadline-starts-before-its-request-and-ends-an-allowance-for-drift-before-the-time-to-live.md): A holder's local deadline starts before its request and ends an allowance for drift before the time to live
- [ADR-1021](../decisions/1021-a-host-holds-one-session-for-its-lifetime-joins-its-membership-with-it-and-closes-it-as-it-stops.md): A host holds one session for its lifetime, joins its membership with it, and closes it as it stops
