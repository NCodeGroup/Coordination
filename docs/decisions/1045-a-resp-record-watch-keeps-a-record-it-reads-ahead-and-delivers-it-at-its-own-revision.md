# 1045. A RESP record watch keeps a record it reads ahead and delivers it at its own revision

- **Status:** Proposed
- **Date:** 2026-11-29
- **Deciders:** NCode Group
- **Amends:** 1029

## Context

[ADR-1029](1029-resp-watches-read-each-written-record-from-the-table-and-membership-events-name-their-group.md) rule 5
has a record watch read each written record it covers and deliver it only when the record's revision is the event's; a
record at a later revision is skipped, since a later event carries the change.

The benchmark that
[ADR-1044](1044-a-providers-benchmark-is-a-load-harness-of-its-own-run-on-demand-against-servers-in-docker.md)
describes, and whose results [the RESP benchmark](../benchmarks/resp.md) records, shows what that costs. With one
caller writing one key back to back, the watch delivered 2,840 of 16,940 writes on Valkey and 1,432 of 16,076 on
Garnet, and with 32 callers almost none. Each read lands on a later revision than its event's, and the event of that
revision reads a later one still, so while a key keeps changing faster than one read round trip the watch never
delivers it. Its view of the key stays stale for as long, against the bounded staleness of
[ADR-1025](1025-resp-notifications-and-watches-are-numbered-in-the-writing-script-published-over-pubsub-and-resync-on-any-doubt.md).

## Decision

**A record watch keeps a record whose read finds it at a later revision than the event's, and delivers it, without
reading it again, when it reaches that revision's event.**

1. **One per key.** A watch holds at most one record per key, the last one it read.
2. **A `w` line** at revision R for a key the watch holds: a held revision of R is delivered and dropped; a held
   revision above R skips the line without a read; a held revision below R is dropped and the record is read.
3. **A `d` line** at revision R drops a held record at or below R.
4. **A resync** drops every held record.
5. **A read that finds no record, or fails,** behaves as ADR-1029 rules 5 and 2 say.
6. This amends ADR-1029 rule 5; the rest of it stands.

Changes still arrive in revision order, and each delivered record is the store's value at its revision, as
[ADR-1014](1014-records-carry-a-keyspace-wide-revision-and-watches-and-transactions-are-written-in-it.md) rule 4 asks.
A busy key is delivered once per read the watch makes, and the reads of events that a held record already covers are
saved.

## Options considered

- **Values in each event.** Rejected in ADR-1029: a transaction's event would carry up to 64 values of 65,536 bytes.
- **Reading a record at the event's revision.** Not possible: the provider keeps no history.
- **Delivering the later record at the earlier event.** Rejected in ADR-1029: it arrives out of revision order.
- **Keeping the record until its event.** Chosen: the watch delivers in order what it already read, and a key that
  changes faster than a read round trip reaches the subscriber once per read.

## Consequences

- A watch holds one record per key whose read ran ahead, at most one per key it covers, until its event or a resync.
- A busy key's view trails the store by about one read round trip, instead of until its writes pause.
- You chose wrong if a prefix watch holds many records ahead at once; then a record that supersedes this one bounds
  what the watch holds.

## References

- [#37](https://github.com/NCodeGroup/Coordination/issues/37)
- [ADR-1014](1014-records-carry-a-keyspace-wide-revision-and-watches-and-transactions-are-written-in-it.md),
  [ADR-1025](1025-resp-notifications-and-watches-are-numbered-in-the-writing-script-published-over-pubsub-and-resync-on-any-doubt.md),
  [ADR-1029](1029-resp-watches-read-each-written-record-from-the-table-and-membership-events-name-their-group.md),
  [ADR-1037](1037-a-resp-subscription-resyncs-on-a-restored-connection-only-in-doubt-and-otherwise-checks-its-channel.md),
  [ADR-1044](1044-a-providers-benchmark-is-a-load-harness-of-its-own-run-on-demand-against-servers-in-docker.md)
- [The RESP benchmark](../benchmarks/resp.md): the run that shows the deliveries
