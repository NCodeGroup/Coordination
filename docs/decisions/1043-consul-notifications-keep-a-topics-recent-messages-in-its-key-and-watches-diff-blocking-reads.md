# 1043. Consul notifications keep a topic's recent messages in its key, and watches diff blocking reads

- **Status:** Proposed (amended by 1059)
- **Date:** 2026-11-29
- **Deciders:** NCode Group

## Context

Notifications and watches have to tell a subscriber when it may have missed something:

- **A notification topic** numbers its messages consecutively. A subscription starts with a resync, delivers each
  message at most once in sequence order, and resyncs whenever the subscriber may have missed one
  ([ADR-1005](1005-notifications-carry-a-sequence-and-tell-a-subscriber-to-resync-and-the-product-brokers-no-messages.md),
  [ADR-1015](1015-occurrences-fail-closed-windows-align-to-the-epoch-and-notifications-number-each-topics-messages.md)
  rule 6). The conformance kit's checker accepts consecutive numbers, or a resync between two that aren't, and a resync
  must carry the last sequence delivered.
- **A watch** on a key or prefix streams written, deleted and resync events in revision order. It starts with a resync
  unless the provider keeps the history after the revision it is given, and after the subscriber applies every event up
  to a revision, its view equals the store at that revision
  ([ADR-1014](1014-records-carry-a-keyspace-wide-revision-and-watches-and-transactions-are-written-in-it.md) rule 4).
  Membership watches follow the same rule.
- **Staleness is bounded**, never indefinite (ADR-1005).

The Consul provider's earlier decisions constrain the answer. A write is a request, a transaction or a bounded loop of
a read and a check-and-set
([ADR-1040](1040-the-consul-provider-runs-each-operation-as-one-request-one-transaction-or-a-bounded-loop-of-a-read-and-a-check-and-set.md)).
A record's revision is its key's `ModifyIndex`, a watch's revision is a recursive read's `X-Consul-Index`, and a sweep
deletes the keys past their deadline
([ADR-1041](1041-consul-state-lives-in-kv-paths-of-escaped-segments-revised-by-consuls-index-and-expired-on-the-callers-clock.md)).
A session's end deletes the keys it holds
([ADR-1042](1042-consul-sessions-delete-what-they-hold-when-they-end-and-a-grants-fencing-token-is-its-keys-creation-index.md)).
The provider's blocking reads wait 50 seconds by default and use the default consistency mode
([ADR-1039](1039-the-consul-provider-speaks-consuls-http-api-through-requests-of-its-own-and-can-share-the-hosts-httpclient.md)
rules 5 and 6).

The forces:

- **F1. Gap detection.** A subscriber learns when a message or a change may be missing, and never takes a gap for a
  complete stream.
- **F2. Latency.** A change reaches a subscriber soon after it commits, without a poll interval.
- **F3. Server load.** The reads that watch do not weigh on Consul's servers when values churn.
- **F4. Convergence.** After a watch applies every change up to an index, its view equals the store at that index.
- **F5. Bounded staleness.** A change a blocking read missed is found within a bounded time.

What Consul offers (read 2026-11-29; sources under References):

- **No history.** Consul keeps no log of past changes. A blocking read, a read with an `index` and a `wait`, answers
  the latest state when the index passes the given one, or when the wait ends, and nothing guarantees that a change
  happened. A recursive read's `X-Consul-Index` is the latest `ModifyIndex` among the keys under the prefix.
- **Blocking reads have rules.** An index that goes backwards, after a restored snapshot, the removal of a list's
  highest key or an upgrade, must be reset, and an index sent is at least 1. The reading loop is rate-limited, with a
  token bucket that has a burst of 2. The wait is 5 minutes by default and 10 at most, plus up to a sixteenth of it.
- **User events.** An event spreads by gossip, with no order and no promise of delivery. An agent lists its 256 most
  recent, and sending one needs the `event:write` permission.
- **Consistency.** The `default` mode reads from the leader, with a short stale window at a leader change; `consistent`
  adds a quorum check and a round trip.
- **Observed** in a test run on 2026-11-29 against `hashicorp/consul:2.0.4` and `2.1.0`:
  - A recursive read's index rose when the highest key under its prefix was deleted, and ignored writes elsewhere.
  - A blocking read with an index above the current one waited out its whole wait.
- **Observed** in a test run on 2026-12-22 against `hashicorp/consul:2.1.1`, a development agent:
  - A read of one absent key answered 404 with the index of the whole store, which writes to other keys raised, and a
    blocking read of a key never written waited out its whole wait while other keys were written, then answered that
    higher index.
  - A read of a present key answered its `ModifyIndex`, and a recursive read the greatest `ModifyIndex` under its
    prefix.
  - A recursive read of a prefix whose keys were all deleted answered 404 at the index of the deletion, and ignored
    later writes elsewhere.
  - A transaction's `lock` by the session that held the key, with the same value, applied and left its `ModifyIndex`
    unchanged; with another value it raised it.
  - Destroying a session deleted the keys it held, and their prefix then answered 404 at the index of the deletion.

## Decision

**A topic is a key that holds its last number and its most recent messages, written by a check-and-set. Each
subscription and watch runs its own loop of blocking reads and delivers what each answer changed. A subscriber resyncs
when it starts, when numbers or the index go backwards, and when a gap outruns what the topic keeps; a read that fails
is made again from the last index.**

1. **Topics.** `_n/<topic>/` holds the last message's number and the most recent messages with their numbers: 16 by
   default and 1 to 64 in the options' `MessagesPerTopic`, at most 64 × 4,096 bytes of payload, under Consul's 512 KB.
   Publishing reads the topic consistently, appends the next number and drops the oldest message past the limit, then
   writes it in a transaction that checks the key is still absent or at the index read, under ADR-1040 rule 4. The key
   is never deleted, so its numbers never start over.
2. **Blocking reads.** Each subscription and each record, membership and election watch starts from one consistent
   read of its key or prefix, then runs its own loop reading with `index` and the `wait` of ADR-1039 rule 6 in the
   default mode. The loop starts again at once after a change, and a token bucket with a burst of 2, refilled one token
   each 250 milliseconds, bounds it when values churn. An answer at the index the loop holds changes nothing and is
   read again. A read that fails as `unavailable` is logged, and the loop waits a second and reads again from the same
   index, at the same address: the provider calls only its one `Address`, so where several servers serve it, the agent
   or balancer at that address chooses the one that answers. Consul keeps the state, not its history, so the next
   answer holds the state after every change the failure hid, and a failed read never resyncs a subscriber by itself.
   A watch that holds a deadline reads no later than it, and at the deadline reads the last answer again on its clock.
   - *One loop each, not one per key.* A loop per subscription needs no shared state or background task, and N
     subscribers to one key make N reads of each change. Sharing one loop per key is left to a later change.
3. **Subscriptions.** A subscription reads the topic, emits a resync carrying the last sequence delivered, 0 at the
   start, and takes the topic's number as its cursor (ADR-1015 rule 6). Each answer delivers the kept messages after
   the cursor, in order, when they continue from it. When the oldest kept message is past the next number, the
   subscription resyncs and takes the topic's number. A topic number below the cursor, or an index below the last,
   resyncs it. A failed read is made again from the last index (rule 2), so the next answer continues from the cursor
   or resyncs, which is what ADR-1015 rule 6 asks of a reconnect.
4. **Record watches.** The first answer emits a resync at its `X-Consul-Index`, since Consul keeps no history, and the
   watch holds each key's `ModifyIndex`. Each answer with a greater index emits a written change for each key added or
   changed, at the key's own `ModifyIndex` in rising order, and a deletion for a key gone, at the answer's index. An
   answer whose changes can't be ordered so, two written at one index or a deletion at or below a written key's index,
   or that holds two deletions, emits one resync at its index instead, so the view equals the store at each revision
   delivered. A lower index resyncs. Each answer treats a key past its deadline on the watcher's clock as absent, as
   every read does (ADR-1041 rule 6), and the watch reads no later than the earliest deadline it holds (rule 2), so an
   expired key leaves the view as a deletion at its deadline, at the last answer's index. A session's end deletes the
   keys the session held and raises the index, so a session-bound key leaves the view when its session ends.
5. **Membership watches.** A group's watch emits its current view first, then a view at each answer whose members
   differ, possibly skipping some (ADR-1013 rule 2).
6. **Election watches.** A role's watch emits its leader or none first, then each change of term or of presence, a
   leader past its deadline on the watcher's clock counting as none from that deadline (rule 2).
7. **Session waits.** A wait on a session is a blocking read of its info (ADR-1042 rule 2).
8. **No periodic check.** A change raises the index past the one a loop holds, so the blocking read that waits on it
   answers at once, and a read made again after a failure answers with the state after every change since the last
   index (rule 2). A wait that ends with no change, 50 seconds and up to a sixteenth more by default, delivers nothing,
   since its answer holds what the subscriber already holds, and no read is made only to look for a change that a loop
   missed.
9. **Declared delivery.** Notifications and record watches declare `delivery.at-most-once-with-gap-detection`: a gap
   the topic fills is never seen, and one it can't is a resync.

## Options considered

| Force | A topic key with recent messages | A topic key with its last message only | A key per message | User events |
| --- | --- | --- | --- | --- |
| F1 gap detection | Consecutive numbers; a gap past the kept messages is a resync | Numbers, but any burst is a gap | Numbers in key names | None: no order, no numbers |
| F2 latency | A blocking read answers on the write | The same | The same | Gossip's delay |
| F3 server load | One write per publish; a read of one key per answer | One small write | A write per message, deletes, and a list read per answer | Gossip traffic |
| F4 convergence | Watches diff each answer, whatever the topic | The same | The same | The same |
| F5 bounded staleness | A blocking read answers each change, rule 8 | The same | The same | An agent's list of 256 and no check |

- **A topic key with recent messages.** Chosen: one write per publish, a blocking read answers it at once, and the
  messages a subscriber missed between two answers are in the key, up to the limit, so a gap it fills is never seen
  and one it cannot fill is detected and becomes a resync.
- **A topic key with its last message only.** Rejected: a blocking read answers only the latest state, so any burst of
  two publishes between two answers would become a resync.
- **A key per message.** Rejected: it adds deletes, a growing list read per answer, and a sweep to keep the same
  retention.
- **User events.** Rejected: they have no order and no promise of delivery, an agent lists only 256, they spread over
  gossip membership and need `event:write`, so a topic over them would declare `delivery.at-most-once`.

## Consequences

- A publish rewrites up to 16 messages through Raft, and a subscriber more than 16 behind resyncs.
- Each answer rereads the whole watched prefix, so a keyspace per tenant keeps watches small.
- Each subscription and watch holds its own blocking read, so the reads of a key grow with its watchers.
- A leader failover keeps acknowledged writes, so numbers continue, and reads that fail during it are made again from
  the last index, so a subscriber resyncs only when the topic can't fill the gap.
- A session's end and an expiry reach a watch as deletions; an expired key leaves a watch's view at its deadline on the
  watcher's clock. Two keys that leave between two answers, or one that leaves beside a later write, reach it as a
  resync.
- A subscriber that resyncs rereads its state, as every subscriber does.
- You chose wrong if resyncs dominate a subscriber's work under normal load. Then a record that supersedes this one
  weighs more kept messages or a key per message.

## References

- [ADR-1005](1005-notifications-carry-a-sequence-and-tell-a-subscriber-to-resync-and-the-product-brokers-no-messages.md),
  [ADR-1013](1013-ownership-is-granted-with-a-fencing-token-and-an-owner-token-and-bound-to-a-session-or-a-time-to-live.md),
  [ADR-1014](1014-records-carry-a-keyspace-wide-revision-and-watches-and-transactions-are-written-in-it.md) and
  [ADR-1015](1015-occurrences-fail-closed-windows-align-to-the-epoch-and-notifications-number-each-topics-messages.md)
- [ADR-1025](1025-resp-notifications-and-watches-are-numbered-in-the-writing-script-published-over-pubsub-and-resync-on-any-doubt.md),
  [ADR-1029](1029-resp-watches-read-each-written-record-from-the-table-and-membership-events-name-their-group.md) and
  [ADR-1034](1034-postgresql-notifications-and-watches-are-numbered-in-the-writing-transaction-kept-in-a-bounded-log-and-woken-by-notify.md),
  the RESP and PostgreSQL counterparts
- [ADR-1039](1039-the-consul-provider-speaks-consuls-http-api-through-requests-of-its-own-and-can-share-the-hosts-httpclient.md),
  whose blocking reads wait,
  [ADR-1040](1040-the-consul-provider-runs-each-operation-as-one-request-one-transaction-or-a-bounded-loop-of-a-read-and-a-check-and-set.md),
  whose check-and-set publishes,
  [ADR-1041](1041-consul-state-lives-in-kv-paths-of-escaped-segments-revised-by-consuls-index-and-expired-on-the-callers-clock.md),
  whose revisions and sweep watches report, and
  [ADR-1042](1042-consul-sessions-delete-what-they-hold-when-they-end-and-a-grants-fencing-token-is-its-keys-creation-index.md),
  whose session ends watches report
- `src/NCode.Coordination.Abstractions/Records/IRecordWatchService.cs`: when a stream resyncs and what its view equals,
  and `src/NCode.Coordination.Testing/Checking/NotificationDeliveryChecker.cs`: what the kit accepts
- [Consul: KV store HTTP API](https://developer.hashicorp.com/consul/api-docs/kv), read 2026-11-29: a recursive read's
  `X-Consul-Index` as the latest `ModifyIndex` under the prefix, and the entry's indexes
- [Consul: Blocking queries](https://developer.hashicorp.com/consul/api-docs/features/blocking), read 2026-11-29:
  `index` and `wait`, the extra sixteenth of the wait, no guarantee of a change, the reset of an index that goes
  backwards, the minimum of 1, and the token bucket with a burst of 2
- [Consul: Consistency modes](https://developer.hashicorp.com/consul/api-docs/features/consistency), read 2026-11-29:
  `default`, `consistent` and `stale`
- [Consul: Event HTTP API](https://developer.hashicorp.com/consul/api-docs/event), read 2026-11-29: gossip with no
  order and no promise of delivery, an agent's 256 most recent events, and `event:write`
- A test run on 2026-11-29 with `Invoke-WebRequest` against `hashicorp/consul:2.1.0` and `2.0.4`, one server each, on
  Docker Desktop for Windows: a recursive read's index rising when the prefix's highest key was deleted and ignoring
  writes elsewhere, and a blocking read with an index above the current one waiting out its wait
- A test run on 2026-12-22 with `Invoke-WebRequest` against `hashicorp/consul:2.1.1`, a development agent, in Docker:
  the indexes answered for an absent key, a present key, a prefix and a deleted prefix, a blocking read of a key never
  written, a `lock` that rewrote the same value, and the deletion of a destroyed session's keys
