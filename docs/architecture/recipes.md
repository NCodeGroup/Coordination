# Recipes

The recipes built from the primitives: locks, barriers, singletons, partition ownership, single-flight, rate limiters
and cache invalidation, and how a caller requires one. It is one of the concept pages of the
[architecture](../architecture.md).

## What a Recipe Is

A recipe is an interface in `NCode.Coordination` whose implementation is built only on the routed primitive services,
which dependency injection resolves. Every operation a recipe makes therefore goes to the bound provider, so a recipe
runs on any provider that keeps what it needs. A recipe is traced as any operation is, keeps no coordination state in
the process and adds no instrument of its own: it is measured as the primitive operations it makes.

A `Recipe` is also a value that names the primitives the recipe uses and the guarantees it relies on for each. The
built-in values are the members of `CoordinationRecipes`, and a host requires them as the sections below describe.

## The Built-in Recipes

`CoordinationRecipes.All` holds one `Recipe` for each row. A need is a primitive and the guarantee the recipe relies on
there, as [guarantees](guarantees.md) defines it.

| Recipe | Service | Relies on |
| --- | --- | --- |
| `lock` | `ILockService` | lease (until failover) |
| `read-write-lock` | `IReadWriteLockService` | lease (until failover), record (until failover), record watch (gap detection) |
| `barrier` | `IBarrierService` | record (until failover), record watch (gap detection) |
| `singleton` | `ISingletonService` | election (until failover) |
| `partition-ownership` | `IPartitionOwnershipService` | membership (no particular guarantee) |
| `single-flight` | `ISingleFlightService` | record (until failover), lease (until failover) |
| `fixed-window-rate-limiter` | `IRateLimiterFactory` | counter (until failover) |
| `sliding-window-rate-limiter` | `IRateLimiterFactory` | counter (until failover) |
| `token-bucket-rate-limiter` | `IRateLimiterFactory` | record (until failover) |
| `cache-invalidation` | `ICacheInvalidationService` | notification (gap detection) |

"Until failover" is the guarantee `consistency.linearizable-until-failover`, and "gap detection" is the guarantee
`delivery.at-most-once-with-gap-detection`. Partition ownership relies on membership with no particular guarantee,
since its assignment is advisory.

## Requiring a Recipe

A host requires a recipe with `RequireRecipe(recipe, feature)` or `RequireRecipe(recipe, feature, keyspace)` on its
coordination builder. The call adds one requirement of the feature for each need of the recipe, on the composition's
default binding or on the bindings of the keyspace. A host whose binding cannot keep them fails to start, as
[guarantees](guarantees.md) describes and [composition](composition.md) shows. The feature name is the caller's; a name
that is not valid throws before any requirement is added.

```csharp
builder.Services.AddCoordination(coordination => coordination
    .AddRespProvider(resp => resp.Configuration = "valkey.internal:6379,ssl=true")
    .Bind(new ProviderBinding(RespCoordinationBuilderExtensions.ProviderName))
    .RequireRecipe(CoordinationRecipes.Lock, "invoicing"));
```

## Keys

A recipe works under the caller's key and adds at most one segment below it for its own state. The caller's key
therefore has at most 15 segments, and the keys under it belong to the recipe: the caller writes nothing there. See
[keys and keyspaces](keys-and-keyspaces.md) for the segment limits.

## Waiting and Outcomes

Acquisition on a primitive never blocks, so waiting belongs to the recipes. These rules hold for every recipe that
waits:

- A recipe waits on a release or a watch, never on a timer, and without fairness.
- It opens one watch per wait, from the revision of the listing before it. A resync rereads the state while the stream
  continues ([notifications and watches](notifications-and-watches.md)).
- A wait returns the grant, or `null` once the session in its terms has ended.
- Failures propagate as the primitives throw them ([operations](operations.md)). A cancellation throws as the
  primitives' operations do.
- State a recipe took for itself before a failure or a cancellation is given back. A failure to give it back is not
  thrown, since the state ends with its time to live or its session, so the outcome or the failure before it stands.
- A recipe that returns a grant leaves the holder's deadline to its caller ([expiry and time](expiry-and-time.md)). A
  singleton relies on its session, whose holder keeps the deadline.

## Locks

`ILockService.AcquireAsync` retries the lease on the resource each time the resource has no holder, and returns the
grant when the lease is acquired. The grant carries the lease's fencing token, which the resource checks. It returns
`null` when the session in the terms has ended. The caller renews and releases the grant with `ILeaseService`, as for
any lease ([sessions and ownership](sessions-and-ownership.md)). A lock promises no fairness: a waiter that sees the
resource free may lose it to another waiter.

## Read-Write Locks

`IReadWriteLockService` gives many readers or one writer at a time on a resource, with the methods `AcquireReadAsync`,
`ReleaseReadAsync`, `AcquireWriteAsync` and `ReleaseWriteAsync`. It is built on leases and records, and its waits have
no fairness, so constant readers can starve a writer. There is no upgrade from a read lock to a write lock and no
reentrancy. The keys under the resource belong to the lock.

- **Writer.** A writer holds the lease `<resource>/writer`, then waits until no reader's record is under the resource.
  `AcquireWriteAsync` returns the `LeaseGrant` of that lease, and the caller renews it with `ILeaseService` and
  releases it with `ReleaseWriteAsync`.
- **Reader.** A reader holds that lease as a probe for at most 30 seconds while it writes its record
  `<resource>/<probe's fencing token>`, bound to its session or time to live. When the probe was lost before its
  release, or its release failed, the reader deletes its record and retries. `AcquireReadAsync` returns a
  `ReadLockGrant`, which the caller releases with `ReleaseReadAsync`.
- **Ordering.** A read grant carries the probe's fencing token, which orders it among the write grants: it is greater
  than every earlier write grant's and less than every later one's. A resource checks the token as it does for a lock.

Each release method returns `true` when the grant was released and `false` when it had already ended.

## Barriers

`IBarrierService.ArriveAndWaitAsync` records a party's arrival at a barrier, then waits until every party has arrived.
Each party writes a record under the barrier's key, named by its participant segment, and a party counts once it is
seen arriving, even when its record later ends. A participant that arrives twice counts once. The barrier's terms give
how many parties it holds, from 1 to 1,000, and how long an arrival lasts. A key is used for one barrier once, and the
barrier's key has at most 15 segments, since each arrival is a record under it.

The call returns `true` once every party has arrived, and `false` when the session in the lifetime ended before the
arrival was recorded.

## Singletons

`ISingletonService.RunAsync` runs work on one node at a time, the leader of a role, built on elections. A candidate
campaigns for the role with its session, and while it leads, the work runs with the leadership and a token that is
cancelled when the role shows another term or none, or when the call is cancelled.

- Work that completes resigns the leadership, and `RunAsync` returns `true`.
- Work stopped by a lost leadership leaves the candidate to campaign again.
- A session that has ended ends the run, and `RunAsync` returns `false`.
- Cancelling the call, or a failure of the work, resigns the leadership and throws.

A former leader's work can still be finishing when the next leader starts, so a resource checks the term, which is the
leadership's fencing token. A singleton promises no fairness among candidates.

## Partition Ownership

`IPartitionOwnershipService` assigns the partitions of a workload to the live members of a group, built on membership.
`ReadAsync` returns the current assignment, and `WatchAsync` streams the current assignment first and then one for each
later membership view. Both return a `PartitionAssignment`, which holds:

- `Group`, the group the assignment is of.
- `Revision`, the revision of the membership the assignment was computed from.
- `PartitionCount`, from 1 to 4,096, which is `PartitionAssignment.MaxPartitions`.
- `GetOwner(partition)`, the member that owns a partition, or `null` when the group had no members.
- `GetPartitions(nodeId)`, the partitions a node owns, in ascending order.

Each partition goes to the live member with the highest rendezvous score for it. The score is the first 8 bytes,
big-endian, of the SHA-256 hash of the member's node id in UTF-8 followed by the partition as a 4-byte big-endian
integer. A tie goes to the member with the ordinally smaller node id. A partition moves only when its owner leaves or a
joining member outscores it, so a change in membership moves as few partitions as it can.

The assignment is advisory: two nodes can each believe they own a partition for a moment, so work that must be
exclusive also takes a lease on the partition ([sessions and ownership](sessions-and-ownership.md)). For that reason
the recipe needs membership with no particular guarantee.

## Single-Flight

`ISingleFlightService.GetOrFetchAsync` returns the value stored under a key, or fetches and stores it when it is
absent, so that one caller fetches while every other caller for the key waits. Its terms, a `SingleFlightTerms`, give
how long the value lives and how long a fetch holds its turn.

A caller that finds no value takes the lease `<key>/fetch` for the fetch's time to live, fetches, writes the value for
its own time to live, and then releases the lease. The other callers wait for the release and read the value. A failed
fetch releases the lease, so the next waiting caller fetches. A fetch that outlives its time to live in the terms may
overlap another. The value is at most `CoordinationLimits.MaxValueLength` bytes, and the call returns the
`StoredRecord` that holds it. The keys under the key belong to the service, so the key has at most 15 segments.

## Rate Limiters

`IRateLimiterFactory` creates a limiter for a key with `CreateFixedWindowLimiter`, `CreateSlidingWindowLimiter` or
`CreateTokenBucketLimiter`. Each returns a `System.Threading.RateLimiting.RateLimiter`, so a host passes it to ASP.NET
Core's rate limiting middleware through `RateLimitPartition.Get`. The counts live on the coordination provider, so
every node that creates a limiter on the same key shares them. A key serves one kind of limit.

- **Fixed window.** One counter for each window, aligned to the Unix epoch ([expiry and time](expiry-and-time.md)). An
  attempt over the limit still counts. The key has at most 15 segments, since the limiter keeps a counter under it for
  each window.
- **Sliding window.** The window splits into 1 to 16 segments, each a counter, and the limiter adds the counts of the
  earlier segments to the current one's.
- **Token bucket.** The limiter keeps its tokens and the time of its last replenishment in one record at the key,
  changed by compare-and-swap and replenished on the caller's clock. A key with no record is a full bucket.

A window or a period is at most 180 days. State lives until it stops counting, plus one minute for clock skew. The
windows and the refill depend on the clocks of the callers agreeing within the window.

A limiter does not queue and does not fail open:

- `AttemptAcquire` answers not acquired, since it cannot reach the provider without blocking.
- `AcquireAsync` never queues, and when it denies a request the lease it returns carries a retry-after.
- A provider failure throws, since a limiter cannot tell whether it guards capacity or abuse.

## Cache Invalidation

`ICacheInvalidationService` tells the cache of every node which entries changed, over a notification topic. An
invalidation names an entry and carries no data. `InvalidateAsync` publishes the entry on a topic, and the entry is at
most `CoordinationLimits.MaxPayloadLength` bytes.

`RunAsync` keeps an `ICacheInvalidationHandler`, the cache the application keeps, free of stale entries until its token
is cancelled or the provider fails. The handler has two methods, `InvalidateAsync(entry)` and `ClearAsync`, and both may
run while the application reads the cache. `RunAsync`:

- clears the cache when the subscription starts;
- invalidates the entry of every message;
- clears the cache on a resync, which tells the subscriber that it may have missed an invalidation
  ([notifications and watches](notifications-and-watches.md));
- clears the cache once more when it stops, so a cache that stops hearing invalidations is empty.

## Related Decisions

- [ADR-1015](../decisions/1015-occurrences-fail-closed-windows-align-to-the-epoch-and-notifications-number-each-topics-messages.md): Occurrences fail closed, windows align to the epoch, and notifications number each topic's messages
- [ADR-1018](../decisions/1018-a-holders-local-deadline-starts-before-its-request-and-ends-an-allowance-for-drift-before-the-time-to-live.md): A holder's local deadline starts before its request and ends an allowance for drift before the time to live
- [ADR-1020](../decisions/1020-recipes-use-only-the-primitives-contracts-declare-the-guarantees-they-rely-on-and-wait-on-releases-and-watches.md): Recipes use only the primitives' contracts, declare the guarantees they rely on, and wait on releases and watches
