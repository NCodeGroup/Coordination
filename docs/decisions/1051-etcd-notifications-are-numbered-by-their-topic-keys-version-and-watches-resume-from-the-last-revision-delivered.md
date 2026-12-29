# 1051. etcd notifications are numbered by their topic key's version, and watches resume from the last revision delivered

- **Status:** Proposed (amended by 1056 and 1069)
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

The etcd provider's earlier decisions constrain the answer. It speaks etcd's JSON gateway through requests of its own,
and a watch is one long HTTP request
([ADR-1047](1047-the-etcd-provider-speaks-etcds-json-gateway-through-requests-of-its-own-and-can-share-the-hosts-httpclient.md)).
A write is a request or a conditional transaction
([ADR-1048](1048-the-etcd-provider-runs-each-operation-as-one-request-or-a-bounded-loop-of-a-read-and-a-conditional-transaction.md)).
A record's revision is the store's revision, and a time to live is a shared lease
([ADR-1049](1049-etcd-state-lives-in-keys-of-escaped-segments-revised-by-the-store-revision-and-expired-by-shared-leases.md)).
A session's end deletes the keys attached to its lease
([ADR-1050](1050-etcd-sessions-are-leases-that-end-what-they-bind-and-a-grants-fencing-token-is-its-keys-creation-revision.md)).

The forces:

- **F1. Gap detection.** A subscriber learns when a message or a change may be missing, and never takes a gap for a
  complete stream.
- **F2. Latency.** A change reaches a subscriber soon after it commits, without a poll interval.
- **F3. Server load.** What watches cost etcd stays small when values churn and when a stream breaks.
- **F4. Convergence.** After a watch applies every change up to a revision, its view equals the store at that revision.
- **F5. A watch on a member that lost its cluster.** A stream on a member cut off from the others is found and moved
  within a bounded time.

What etcd offers (read 2026-11-29; sources under References):

- **A history.** etcd keeps every revision's changes until they are compacted, and a watch is ordered, unique, reliable
  within that history, atomic per revision and resumable from the last revision received. A watch is created with a
  `start_revision`, inclusive, and can ask for the previous value of a key (`prev_kv`) and for progress notifications
  (`progress_notify`), which bookmark a revision when nothing else is happening. The progress interval is 10 minutes by
  default.
- **Compaction.** The history must be compacted, and automatic compaction is off by default. A member over its space
  quota raises an alarm that leaves the cluster taking only reads and deletes.
- **Versions.** A key's version counts its writes since its creation, and starts at 1 again when the key is deleted and
  put again.
- **Observed** in a test run on 2026-11-29 against `v3.7.4`, `v3.6.17` and `v3.5.36`, and a cluster of three `v3.7.4`
  members:
  - A watch from a past revision replayed every event after it, each with its `mod_revision`, and the previous value
    when asked. A lease's expiry arrived as a DELETE at its revision.
  - A watch from a compacted revision answered `created`, then `canceled` with `compact_revision`, and left its HTTP
    stream open. A range at a compacted revision got 400 with `code` 11.
  - A key deleted and put again took `version` 1.
  - With two of three members paused, the third answered a linearizable range with 503 and `code` 14, a put and a lease
    grant with 504 and `code` 4, each after 7 seconds, and a serializable range at once.
  - Every release served `/v3/*` on its client port, answered a field at its default value by leaving it out, and
    ignored a request field it didn't know.

## Decision

**A topic is a key whose version numbers its messages. Subscriptions and watches stream etcd's watch from the revision
after the last they delivered, one stream per subscription or watch, and resume on another member from that revision
when a stream breaks. A subscriber resyncs when it starts without a revision etcd still holds, on a gap, and when the
revision to resume from was compacted.**

1. **Topics.** `_n/<topic>/` holds the last message's payload, at most 4,096 bytes, with no lease. Publishing is one
   put; the message's number is the key's version after it, the previous version plus one, or 1 (ADR-1015 rule 6),
   which the put's watch event carries. The key is never deleted, since a key put again starts at version 1.
2. **Streams.** Each subscription and each record, membership or election watch runs its own etcd watch of its key or
   range, an HTTP request to `/v3/watch` with `prev_kv` and `progress_notify`, from the revision after the last it
   delivered; no two share a stream, since each starts from a revision of its own. The provider closes a stream that
   etcd cancels, which the gateway leaves open. A cancellation without `compact_revision`, as for a token etcd no
   longer accepts, makes the user authenticate again and the stream open again once, and a second in a row fails the
   stream as `unavailable`.
3. **Subscriptions.** A subscription reads the topic, emits a resync carrying the last sequence delivered, 0 at the
   start, takes the topic's version as its cursor, and watches from the read's revision plus one. A put whose version
   follows the cursor is delivered; a greater version is a gap, which resyncs and takes that version.
4. **Record watches.** From a revision etcd still holds, the watch replays every change after it; from none, or from a
   compacted one (`canceled` with `compact_revision`), it reads the key or prefix, emits a resync at the read's
   revision, and watches from there. A put is a written change at its `mod_revision`, a delete a deletion at its
   revision; a prefix watch reads a deletion's key from `prev_kv`'s envelope, and a deletion without `prev_kv`, which
   etcd leaves out once it compacted the value before it, resyncs at its revision. A lease's end arrives as deletions
   at its revision, and a revision's events arrive together.
5. **Resuming.** A stream that breaks, by a failed connection, an error status or rule 9's check, is created again on
   the next endpoint, a second later when it gave no response, from the revision after the last event it delivered or
   the last progress notification's revision, and delivers what it missed, with no resync, since etcd's watch loses
   nothing within its history; the contracts' resync on a reconnect is for a reconnect that may have missed a change
   (ADR-1014 rule 4), as
   [ADR-1037](1037-a-resp-subscription-resyncs-on-a-restored-connection-only-in-doubt-and-otherwise-checks-its-channel.md)
   reads it for the RESP provider. A resume from a compacted revision resyncs as rule 4 says, and so does a stream
   that carries a response longer than `MaxResponseBytes`, which a long replay may give, or a change without its key,
   which etcd never sends: the watch closes it and reads its keys again.
6. **Membership watches.** A group's watch emits its current view first, from one range, then a view after each watch
   response whose events change its members, at that response's last revision
   ([ADR-1013](1013-ownership-is-granted-with-a-fencing-token-and-an-owner-token-and-bound-to-a-session-or-a-time-to-live.md)
   rule 2).
7. **Election watches.** A role's watch emits its leader or none first, then each change of term or of presence.
8. **Session waits.** A wait reads the session's marker and watches it until its deletion; an absent marker is an ended
   session (ADR-1050 rule 2).
9. **The periodic check.** Every interval, 30 seconds by default and set in the options as `WatchCheckInterval`, the
   seam sends each stream's member a linearizable range of the watched key or prefix, keys only, with
   `min_mod_revision` one above the stream's last delivered or notified revision, sorted by `mod_revision` from the
   greatest and limited to one key, since etcd's `count_only` counts every key of the range whatever its
   `min_mod_revision`. A failed read, as from a member without a leader, or a key whose `mod_revision` the stream
   still hasn't delivered at the next check, resumes the stream on the next endpoint (rule 5).
10. **Declared delivery.** Notifications and record watches declare `delivery.at-most-once-with-gap-detection`.
11. **Compaction.** The provider never compacts. The readme asks operators to turn on etcd's auto-compaction, which is
    off by default, since an uncompacted history fills the space quota, whose alarm leaves etcd taking only reads and
    deletes; a subscriber further behind than the retention resyncs.
12. **Logging.** A stream that fails or can't be opened, a check that fails, a stream that falls behind its check, a
    response longer than the limit and a change without its key are logged at `Warning` as 5001 `WatchStreamFailed`,
    5002 `WatchCheckFailed`, 5003 `WatchStreamStalled`, 5004 `WatchResponseTooLong` and 5005 `WatchEventUnreadable`
    ([ADR-1035](1035-the-providers-log-every-failure-their-background-work-catches-with-event-ids-of-their-own.md)).

## Options considered

| Force | A topic key numbered by its version | A key per message | A topic key holding a counter written by a loop | Gateway streams resumed only by resync |
| --- | --- | --- | --- | --- |
| F1 gap detection | Consecutive versions; a greater one is a gap and a resync | Numbers in key names, a range to find a gap | A counter, but a lost write is a gap | Every break is a resync |
| F2 latency | A watch answers on the put | The same | The same | The same |
| F3 server load | One put per publish; one stream per subscription or watch | A put and a delete or a lease per message, a growing range per subscriber | A read and a `Txn` per publish, contending | A reread by every subscriber at every break |
| F4 convergence | Watches replay from a revision, or read and resync | The same | The same | A read and a resync at every break |
| F5 a member without its cluster | The periodic check moves the stream within an interval and 7 seconds | The same | The same | The same, and a resync |

- **A topic key numbered by its version.** Chosen: one put per publish and no contention, and numbers that etcd keeps
  across compaction, since a key's version is not part of the history. A subscriber that was away is caught up from the
  history, or resyncs when the history is gone.
- **A key per message.** Rejected: a delete or a lease per message keeps the range short, and a growing range per
  subscriber costs a read on every start and every gap.
- **A topic key holding a counter written by a loop.** Rejected: a read and a `Txn` per publish, contending between
  publishers, for numbers the key's version already gives.
- **Gateway streams resumed only by resync.** Rejected: a reconnect costs every subscriber a reread though etcd lost
  nothing within its history.

## Consequences

- A subscriber that falls behind compaction resyncs, so the retention bounds how long a node may be away without
  rereading.
- Each subscription and watch holds one HTTP stream, and the periodic check costs one small read per stream per
  interval; two subscriptions of one topic hold two streams.
- A stream on a member cut off from its cluster moves within an interval and 7 seconds.
- A session's end and an expiry reach a watch as deletions at the revision etcd ends the lease.
- An uncompacted history fills the space quota, so the operator turns on auto-compaction, which the provider does not.
- You chose wrong if resumed streams miss changes that the history held. Then a record that supersedes this one resyncs
  on every break.

## References

- [ADR-1005](1005-notifications-carry-a-sequence-and-tell-a-subscriber-to-resync-and-the-product-brokers-no-messages.md),
  [ADR-1013](1013-ownership-is-granted-with-a-fencing-token-and-an-owner-token-and-bound-to-a-session-or-a-time-to-live.md),
  [ADR-1014](1014-records-carry-a-keyspace-wide-revision-and-watches-and-transactions-are-written-in-it.md) and
  [ADR-1015](1015-occurrences-fail-closed-windows-align-to-the-epoch-and-notifications-number-each-topics-messages.md)
- [ADR-1025](1025-resp-notifications-and-watches-are-numbered-in-the-writing-script-published-over-pubsub-and-resync-on-any-doubt.md),
  [ADR-1029](1029-resp-watches-read-each-written-record-from-the-table-and-membership-events-name-their-group.md),
  [ADR-1034](1034-postgresql-notifications-and-watches-are-numbered-in-the-writing-transaction-kept-in-a-bounded-log-and-woken-by-notify.md)
  and
  [ADR-1043](1043-consul-notifications-keep-a-topics-recent-messages-in-its-key-and-watches-diff-blocking-reads.md), the
  RESP, PostgreSQL and Consul counterparts
- [ADR-1037](1037-a-resp-subscription-resyncs-on-a-restored-connection-only-in-doubt-and-otherwise-checks-its-channel.md),
  whose reading of a reconnect rule 5 follows
- [ADR-1047](1047-the-etcd-provider-speaks-etcds-json-gateway-through-requests-of-its-own-and-can-share-the-hosts-httpclient.md),
  whose requests carry the watch,
  [ADR-1048](1048-the-etcd-provider-runs-each-operation-as-one-request-or-a-bounded-loop-of-a-read-and-a-conditional-transaction.md),
  whose put publishes,
  [ADR-1049](1049-etcd-state-lives-in-keys-of-escaped-segments-revised-by-the-store-revision-and-expired-by-shared-leases.md),
  whose revisions and leases watches report, and
  [ADR-1050](1050-etcd-sessions-are-leases-that-end-what-they-bind-and-a-grants-fencing-token-is-its-keys-creation-revision.md),
  whose session ends watches report
- `src/NCode.Coordination.Abstractions/Records/IRecordWatchService.cs`: when a stream resyncs and what its view equals,
  and `src/NCode.Coordination.Testing/Checking/NotificationDeliveryChecker.cs`: what the kit accepts
- [etcd: API reference](https://etcd.io/docs/v3.7/dev-guide/api_reference_v3/), read 2026-11-29: the watch-create
  message's `start_revision`, `progress_notify` and `prev_kv`, a range's `count_only` and `min_mod_revision`, and a
  put's `prev_kv`
- [etcd: etcd API](https://etcd.io/docs/v3.7/learning/api/), read 2026-11-29: revisions, the watch events PUT and
  DELETE, and `compact_revision` for a watch on a compacted revision
- [etcd: KV API guarantees](https://etcd.io/docs/v3.7/learning/api_guarantees/), read 2026-11-29: watch events ordered,
  unique, reliable within the history window, atomic per revision and resumable from the last revision received, and
  progress notifications as bookmarks
- [etcd: Configuration options](https://etcd.io/docs/v3.7/op-guide/configuration/), read 2026-11-29: automatic
  compaction off by default and a progress-notify interval of 10 minutes
- [etcd: Maintenance](https://etcd.io/docs/v3.7/op-guide/maintenance/), read 2026-11-29: the history must be
  compacted, and a member over its space quota raises an alarm that leaves the cluster accepting only reads and deletes
- A test run on 2026-11-29 with `Invoke-WebRequest` and `HttpClient` against `quay.io/coreos/etcd` `v3.7.4`, `v3.6.17`
  and `v3.5.36`, one member each, and a cluster of three `v3.7.4` members, on Docker Desktop for Windows, Linux engine
  29.8.2: the gateway's fields and their defaults, a watch replaying from a past revision with `mod_revision` and
  `prev_kv`, a lease's expiry as a DELETE, a watch from a compacted revision answering `canceled` with
  `compact_revision` and leaving its stream open, a range at a compacted revision, the version of a key put again, and
  the failures of a member without a leader
