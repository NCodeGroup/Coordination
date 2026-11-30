# Primitives

The fourteen primitives, each with the page that covers it by what it holds (ownership, state or signals), and how to
choose one. It is one of the concept pages of the [architecture](../architecture.md).

## The Primitives

`Primitives.All` lists the built-in primitives in this order. Each has one interface that a provider implements and
that a caller resolves from dependency injection.

| Primitive      | Interface              | Holds                                                         | Page                                                         |
| -------------- | ---------------------- | ------------------------------------------------------------- | ------------------------------------------------------------ |
| `session`      | `ISessionService`      | A node's session, which lives while the node keeps it alive   | [sessions and ownership](sessions-and-ownership.md)          |
| `membership`   | `IMembershipService`   | The set of live sessions that make up a group                 | [sessions and ownership](sessions-and-ownership.md)          |
| `lease`        | `ILeaseService`        | Exclusive ownership of a key for a limited time               | [sessions and ownership](sessions-and-ownership.md)          |
| `semaphore`    | `ISemaphoreService`    | A limited number of holders of a key at once                  | [sessions and ownership](sessions-and-ownership.md)          |
| `election`     | `IElectionService`     | One leader chosen among the candidates for a key              | [sessions and ownership](sessions-and-ownership.md)          |
| `claim`        | `IClaimService`        | A first-come reservation of a key                             | [sessions and ownership](sessions-and-ownership.md)          |
| `record`       | `IRecordService`       | A stored value under a key, with a revision                   | [records and state](records-and-state.md)                    |
| `record-watch` | `IRecordWatchService`  | A stream of the changes to records                            | [notifications and watches](notifications-and-watches.md)    |
| `transaction`  | `ITransactionService`  | Several record changes applied together or not at all         | [records and state](records-and-state.md)                    |
| `occurrence`   | `IOccurrenceService`   | A dated event recorded once under a key                       | [records and state](records-and-state.md)                    |
| `set`          | `ISetService`          | A collection of distinct members under a key                  | [records and state](records-and-state.md)                    |
| `counter`      | `ICounterService`      | A number that callers add to under a key                      | [records and state](records-and-state.md)                    |
| `sequence`     | `ISequenceService`     | Numbers that increase under a key                             | [records and state](records-and-state.md)                    |
| `notification` | `INotificationService` | A message sent to the nodes that subscribed to a key          | [notifications and watches](notifications-and-watches.md)    |

[Recipes](recipes.md) build locks, read-write locks, barriers, singletons, partition ownership, single-flight, rate
limiters and cache invalidation from these primitives.

## Choosing a Primitive

| Need                                                                      | Primitive or recipe                                    |
| ------------------------------------------------------------------------- | ------------------------------------------------------ |
| A one-time value, such as a token id or nonce, accepted once              | `occurrence`                                           |
| A value redeemed exactly once                                             | `record` (take)                                        |
| A small value updated by compare-and-swap with sliding expiry             | `record`                                               |
| Members found by a key, each expiring on its own                          | `set`                                                  |
| A resource that one holder writes at a time                               | `lease` with a fencing token, or the lock recipe       |
| At most N holders                                                         | `semaphore`                                            |
| One node leads a role                                                     | `election`, or the singleton recipe                    |
| One node runs each interval's pass                                        | `claim`                                                |
| Usage in a window against limits                                          | `counter`, or the rate limiter recipes                 |
| Unique increasing numbers                                                 | `sequence`                                             |
| Several records changed together on conditions                            | `transaction`                                          |
| A change that reaches every node                                          | `notification`, or the cache invalidation recipe       |
| Configuration read and followed under a prefix                            | `record` with a prefix watch                           |
| Which nodes are alive and where                                           | `session` and `membership`                             |
| Which node owns each partition                                            | The partition ownership recipe                         |
| Many readers or one writer                                                | The read-write lock recipe                             |
| Every party reaching a point first                                        | The barrier recipe                                     |
| One fetch while the others wait                                           | The single-flight recipe                               |

## What Every Primitive Shares

- A primitive lives in a keyspace and is addressed by a `CoordinationKey`; see
  [keys and keyspaces](keys-and-keyspaces.md).
- A caller resolves a primitive from dependency injection as its interface, and the composition routes each call to the
  bound provider; see [composition](composition.md).
- Each operation has a name and carries guarantee dimensions; a result reports an outcome and a
  `CoordinationException` reports a failure; see [operations](operations.md).
- A provider declares the guarantees it keeps for each primitive; see [guarantees](guarantees.md).
- Expiry is a duration, never an instant; see [expiry and time](expiry-and-time.md).
- A provider declares each primitive supported or unsupported, with a reason; see [providers](providers.md).
- The vocabulary is open: a provider may name a primitive of its own with `new Primitive(name)`.

The product is not a database, cache or broker. A record value is at most 65,536 bytes, a notification payload is at
most 4,096 bytes, and there are no durable queues; see the [design](../designs/coordination.md).

## Related Decisions

- [ADR-1000](../decisions/1000-ncode-coordination-is-a-general-coordination-library-for-the-nodes-of-a-cluster.md): NCode.Coordination is a general coordination library for the nodes of a cluster
- [ADR-1002](../decisions/1002-primitives-declare-guarantees-and-the-composition-refuses-a-requirement-no-provider-meets.md): Primitives declare guarantees, and the composition refuses a requirement no provider meets
- [ADR-1004](../decisions/1004-a-node-holds-a-session-that-binds-its-leases-and-membership-and-every-lease-grant-carries-a-fencing-token.md): A node holds a session that binds its leases and membership, and every lease grant carries a fencing token
- [ADR-1005](../decisions/1005-notifications-carry-a-sequence-and-tell-a-subscriber-to-resync-and-the-product-brokers-no-messages.md): Notifications carry a sequence and tell a subscriber to resync, and the product brokers no messages
- [ADR-1012](../decisions/1012-each-primitive-is-an-interface-whose-operations-are-named-with-the-guarantee-dimensions-they-carry.md): Each primitive is an interface whose operations are named with the guarantee dimensions they carry
