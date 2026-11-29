# 1052. A RESP record watch reads the records of the events queued for it in one call

- **Status:** Proposed
- **Date:** 2026-11-29
- **Deciders:** NCode Group
- **Amends:** 1029

## Context

[ADR-1029](1029-resp-watches-read-each-written-record-from-the-table-and-membership-events-name-their-group.md) rule 1
gives a subscription one queue of at most 1,024 signals, and a signal that finds it full is dropped, so the
subscription resyncs. Its rule 5 has a record watch read each written record it covers, and
[ADR-1045](1045-a-resp-record-watch-keeps-a-record-it-reads-ahead-and-delivers-it-at-its-own-revision.md) keeps a
record read ahead of its event until the watch reaches it. Each read is one script call, one round trip after
another, so a watch handles events no faster than one read for each write no held record covers.

Measured by the benchmark that
[ADR-1044](1044-a-providers-benchmark-is-a-load-harness-of-its-own-run-on-demand-against-servers-in-docker.md)
describes, in a run on 2026-11-29, Release build: with 32 callers writing their own records under one prefix of one
keyspace, 25,455 writes a second on Valkey and 16,075 on Garnet, the watch on that prefix resynced 170 times on
Valkey and 106 on Garnet in 10 seconds, and delivered 4,797 of 307,060 writes and 3,316 of 194,817. The keyspace
writes faster than the watch reads, so its queue fills: ADR-1029's sign of a wrong choice, resyncs from a full queue
that are common. These forces bear on the remedy:

- **F1. Order and values.**
  [ADR-1014](1014-records-carry-a-keyspace-wide-revision-and-watches-and-transactions-are-written-in-it.md) rule 4
  asks for changes in revision order, each record the store's value at its revision, and the provider keeps no
  history.
- **F2. Event size.** A transaction writes up to 64 records of up to 65,536 bytes, and every subscriber of a
  keyspace's watch channel receives every event of the keyspace.
- **F3. A script's cost.** Every keyspace script first reads the server's time and removes expired records,
  sessions and grants, on the server that also serves the writers
  ([ADR-1027](1027-resp-records-live-in-one-table-per-keyspace-indexed-by-digests-of-their-segments.md) and
  [ADR-1028](1028-resp-ownership-state-lives-in-fixed-keys-per-keyspace-bound-to-sessions-through-one-index.md)).
- **F4. A queue's bound.** A queue of any bound fills while its reader stays slower than its writers, and an
  unbounded one holds every message in memory.

## Decision

**A record watch takes, with each event it waits for, the events already queued behind it, and reads the records
those events wrote in one script call of up to 64 records.**

1. **The batch.** With each event it waits for, the watch takes, without waiting, the events already in its queue,
   until it holds 1,024 events, its events write 64 or more records it covers, or it takes a resync, which ends the
   batch.
2. **What it reads.** It reads each record the batch writes that it covers, once, unless the record it holds for the
   key (ADR-1045) is at or above the key's last write in the batch.
3. **One call.** The script `record-read-many` reads up to 64 records of one keyspace and returns each one's revision
   and value, or that it is absent. A batch that needs more than 64 records reads them in calls of 64, one after
   another.
4. **Delivery.** The watch then goes through the batch's changes in order, as ADR-1029 rule 5 and ADR-1045 say, with
   each record's result standing for the read of every write of its key in the batch: a held record or a result at
   the write's revision is delivered, a result above it is held, and an absent record or a result below it delivers
   nothing. A delete is delivered at its revision, and a resync that ended the batch follows its changes.
5. **Failures.** A call that fails is logged once for the batch, as event 3002 of
   [ADR-1035](1035-the-providers-log-every-failure-their-background-work-catches-with-event-ids-of-their-own.md),
   and puts the watch in doubt, as ADR-1029 rule 2 says; the writes whose records it didn't read deliver nothing,
   and the next check resyncs.
6. This amends ADR-1029 rule 5; ADR-1029 rule 1's queue and ADR-1045's rules stand.

Each read happens after every event of its batch, so it finds each key at or above the key's last write in the
batch, and the watch keeps the order and values F1 asks for. A read's round trip is paid once per batch, not once
per write: the more events queue behind the watch, the more each call covers.

## Options considered

- **Values in each event.** Rejected (F2): an event would carry up to 64 values of 65,536 bytes to every subscriber
  of its keyspace, whether it watches those keys or not.
- **A larger queue.** Rejected (F4): while the watch reads slower than the keyspace writes, a larger bound only
  delays the resync and holds more messages in memory.
- **One read per record, sent without waiting.** Rejected (F3): it saves the round trips but runs a script's start
  once per record on the server that serves the writers.
- **Reading the records of several queued events in one call.** Chosen: one round trip and one script's start per
  call, and the watch keeps pace while one call per batch is faster than the keyspace fills its queue.

## Consequences

- A watch makes one call per batch of up to 64 records, instead of one per write it reads.
- A call's reply holds up to 64 values of up to 65,536 bytes, at most 4 MiB.
- The first change of a batch waits for the reads of the whole batch.
- You chose wrong if resyncs from a full queue stay common at the benchmark's load, or a batch's call costs the
  server more than the reads it replaces; then a record that supersedes this one weighs values in events again.

## References

- [#89](https://github.com/NCodeGroup/Coordination/issues/89)
- [ADR-1014](1014-records-carry-a-keyspace-wide-revision-and-watches-and-transactions-are-written-in-it.md),
  [ADR-1027](1027-resp-records-live-in-one-table-per-keyspace-indexed-by-digests-of-their-segments.md),
  [ADR-1028](1028-resp-ownership-state-lives-in-fixed-keys-per-keyspace-bound-to-sessions-through-one-index.md),
  [ADR-1029](1029-resp-watches-read-each-written-record-from-the-table-and-membership-events-name-their-group.md),
  [ADR-1035](1035-the-providers-log-every-failure-their-background-work-catches-with-event-ids-of-their-own.md),
  [ADR-1044](1044-a-providers-benchmark-is-a-load-harness-of-its-own-run-on-demand-against-servers-in-docker.md),
  [ADR-1045](1045-a-resp-record-watch-keeps-a-record-it-reads-ahead-and-delivers-it-at-its-own-revision.md)
- [The RESP benchmark](../benchmarks/resp.md): what a watch delivers under load with this record
