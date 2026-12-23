# Notifications and Watches

The signal primitives: notifications, record watches and the resyncs that tell a watcher to read the state again. It is
one of the concept pages of the [architecture](../architecture.md).

## Signals, Not Data

A notification is a coordination signal: it names what changed, and a subscriber reads the state from where it lives.
The product carries no durable queues, routing or consumer groups. Work that must run is a job for a dispatcher or a
message for a broker, and coordination supplies only the claim or lease that keeps two nodes from running it, as the
[recipes](recipes.md) show. With `delivery.at-most-once-with-gap-detection`, a cache kept by notifications is stale for
at most the time to the next notification or resync, never indefinitely.

## Notifications

`INotificationService` has two methods:

- `PublishAsync(topic, payload)` sends a payload of at most 4,096 bytes on a topic, which is a `CoordinationKey`. The
  payload names what changed, never the state itself. The provider reads the payload before the returned task completes,
  so the caller may reuse its buffer then.
- `SubscribeAsync(topic)` streams `Notification`s of the topic until the caller cancels or the provider fails.

A `Notification` has a `Kind`, the `Topic`, a `Sequence`, a `Payload` and `IsResync`, which is true for a resync.
`NotificationKind` has two members:

| Outcome   | Meaning                                                                                      |
| --------- | -------------------------------------------------------------------------------------------- |
| `Message` | A message published on the topic.                                                            |
| `Resync`  | The subscriber may have missed messages: it rereads the state the topic announces.           |

The sequences of a topic's messages are consecutive. A resync carries the last sequence delivered before it, or 0 when
none, and an empty payload. A stream starts with a resync, delivers each message at most once, in sequence order, and
delivers a resync on a gap or a reconnect.

## Record Watches

`IRecordWatchService` watches records, as the [records and state](records-and-state.md) page describes them.
`WatchKeyAsync` watches one key and `WatchPrefixAsync` watches the records under a prefix. Each takes an optional
revision, `after`, and streams `RecordChange`s in revision order. A `RecordChange` has a `Kind`, a `Key`, a `Record`, a
`Revision` and `IsResync`. `RecordChangeKind` has three members:

| Outcome   | Meaning                                                                                                   |
| --------- | --------------------------------------------------------------------------------------------------------- |
| `Written` | A record was written.                                                                                     |
| `Deleted` | A record was deleted, or it expired.                                                                      |
| `Resync`  | The subscriber may have missed changes: it rereads the records, then applies the changes after the revision. |

A written change carries the record, and a deleted change carries the key and the revision of the deletion. A resync
carries no key, and its revision is the one after which the subscriber applies changes once it has reread the records.

The stream starts with a resync, unless the provider keeps the history after the given revision, which it replays. A
key's intermediate values may be skipped, but once the subscriber applies every change up to a revision, its view equals
the store at that revision. A watch is a notification topic whose sequence is the records' revision. A cache lists the
records, then watches from the listing's revision.

## Resyncs

On a resync the subscriber rereads what the topic or the prefix covers, then applies the events that follow. A
subscriber rereads on every resync, so a resync costs a read and never costs correctness.

The built providers resync a subscription or a watch after any doubt:

- after a gap in the numbers, or a number that goes backwards;
- after a lost and restored connection;
- after a periodic check, every `CheckInterval`, 5 seconds by default, for RESP and PostgreSQL both.

PostgreSQL also resyncs when its log no longer holds an entry a subscriber needs. It keeps its change and topic logs for
`LogRetention`, 5 minutes by default. The [RESP provider](../../src/NCode.Coordination.Resp/README.md) and the
[PostgreSQL provider](../../src/NCode.Coordination.PostgreSql/README.md) list every condition for their own servers.

The Consul provider keeps no log: the subscriptions and watches of one key or prefix share one loop of blocking reads,
and each delivers what each answer it takes changed. It resyncs when a topic's numbers or Consul's index go backwards,
when a gap outruns the messages a topic keeps, `MessagesPerTopic`, 16 by default, and when a record watch's answer holds
changes it can't deliver in revision order. A read that fails is made again from the last index, at the same address,
which misses nothing, since each answer holds the whole state. It runs no periodic check: a change raises Consul's
index, so the blocking read that waits on it answers at once; the
[Consul provider](../../src/NCode.Coordination.Consul/README.md) lists its conditions.

## Membership and Election Watches

A membership watch and an election watch stream views of state, not changes: the current view first, then later views,
possibly skipping some. They need no resync events, because each view replaces the one before it. The
[sessions and ownership](sessions-and-ownership.md) page describes both.

## Delivery Guarantees

A provider declares one of two delivery guarantees for record watches and notifications:

- `delivery.at-most-once-with-gap-detection`: a message can be lost, but never without a resync after it.
- `delivery.at-most-once`: a message can be lost, and a miss can go unnoticed.

Every built provider declares the first for record watches and notifications. A provider whose server can't number a
topic's messages declares the second, and a feature that needs gap detection refuses it. The cache invalidation recipe
builds on notifications, as the [recipes](recipes.md) page shows, and the [guarantees](guarantees.md) page owns the
vocabulary.

## Related Decisions

- [ADR-1005](../decisions/1005-notifications-carry-a-sequence-and-tell-a-subscriber-to-resync-and-the-product-brokers-no-messages.md): Notifications carry a sequence and tell a subscriber to resync, and the product brokers no messages
- [ADR-1014](../decisions/1014-records-carry-a-keyspace-wide-revision-and-watches-and-transactions-are-written-in-it.md): Records carry a keyspace-wide revision, and watches and transactions are written in it
- [ADR-1015](../decisions/1015-occurrences-fail-closed-windows-align-to-the-epoch-and-notifications-number-each-topics-messages.md): Occurrences fail closed, windows align to the epoch, and notifications number each topic's messages
- [ADR-1025](../decisions/1025-resp-notifications-and-watches-are-numbered-in-the-writing-script-published-over-pubsub-and-resync-on-any-doubt.md): RESP notifications and watches are numbered in the writing script, published over Pub/Sub, and resync on any doubt
- [ADR-1034](../decisions/1034-postgresql-notifications-and-watches-are-numbered-in-the-writing-transaction-kept-in-a-bounded-log-and-woken-by-notify.md): PostgreSQL notifications and watches are numbered in the writing transaction, kept in a bounded log and woken by NOTIFY
- [ADR-1043](../decisions/1043-consul-notifications-keep-a-topics-recent-messages-in-its-key-and-watches-diff-blocking-reads.md): Consul notifications keep a topic's recent messages in its key, and watches diff blocking reads
