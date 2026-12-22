# 1056. The watches of one etcd key or prefix share one stream while it hasn't passed their revision

- **Status:** Proposed
- **Date:** 2026-12-22
- **Deciders:** NCode Group
- **Amends:** 1051

## Context

[ADR-1051](1051-etcd-notifications-are-numbered-by-their-topic-keys-version-and-watches-resume-from-the-last-revision-delivered.md)
rule 2 gives each subscription and each record, membership or election watch an etcd watch of its own, one long HTTP
request to `/v3/watch`, since each starts from a revision of its own. Its consequences name the cost: each stream holds
a connection to etcd, the periodic check of rule 9 sends each stream's member one read per interval, and two
subscriptions of one topic hold two streams. A host whose nodes run many subscriptions of one topic, or many watches of
one group's membership, holds as many streams of the same keys
([#150](https://github.com/NCodeGroup/Coordination/issues/150)).

The forces:

- **F1. Server load.** The streams and checks a host's watches cost etcd grow with the keys they watch, not with the
  watches of each key.
- **F2. Every change at or after a watch's revision.** A watch delivers each change of its keys from its own revision
  in revision order, and a shared stream never makes it skip one or deliver one before that revision (ADR-1051 rules
  4 and 5).
- **F3. A slow reader.** A watch whose subscriber reads slowly never holds back the other watches of its keys.
- **F4. One failure, one outcome.** A stream that resyncs or fails reaches each watch that reads it as it would reach
  a watch of its own.

What etcd offers: one watch stream of a key or a prefix carries each change of its keys from its `start_revision`, in
revision order (ADR-1051's references).

## Decision

**The watches of one key or prefix read one shared stream while it hasn't passed their revision. A watch whose
revision the stream has passed, or that falls too far behind it, reads a stream of its own from the revision after the
last change it read. A session or release wait keeps a stream of its own.**

1. **One stream per key or prefix.** The provider keeps at most one shared stream per watched key or prefix, from the
   revision of the first watch that opens it. The stream resumes and is checked as ADR-1051 rules 5 and 9 say, once
   for every watch that reads it.
2. **Joining.** A watch joins the key's stream when the stream's next revision, one above the last change it delivered
   or the last progress notification's revision, is at or below the watch's revision, so the stream still owes every
   change the watch needs. A watch from an earlier revision reads a stream of its own, which etcd replays from that
   revision.
3. **Delivery.** The stream hands each response's changes to every watch that reads it; a watch drops the changes
   before its own revision.
4. **A slow reader.** Each watch holds at most 256 responses it hasn't read. The stream lets go of a watch that holds
   that many, which reads what it holds and then reads a stream of its own from the revision after the last change it
   read, with no resync, since etcd's history still holds what it missed.
5. **Resync and failure.** A resync of the stream, after a compaction, a response longer than `MaxResponseBytes` or a
   change without its key, reaches every watch that reads it, and ends the stream. A failure that ends the stream, as
   two cancellations in a row, fails every watch that reads it.
6. **Closing.** The stream closes once the last watch that reads it ends.
7. **Waits.** A session's or a release's wait (ADR-1051 rule 8) keeps a stream of its own: it ends at the first
   deletion of its key, and a stream of its own reads nothing past it.

This record amends ADR-1051 rule 2 and its consequence that each subscription and watch holds one HTTP stream; its
other rules stand.

## Options considered

| Force | One stream per key or prefix, joined while it hasn't passed a watch's revision | One stream per watch | One stream per key that keeps recent changes for a late watch | One stream of every watched key |
| --- | --- | --- | --- | --- |
| F1 server load | One stream and one check per key, and one per late or slow watch | One stream and one check per watch | One stream and one check per key | One stream for the host |
| F2 every change from a watch's revision | The stream owes each change at or after the revision; a late watch reads etcd's replay | etcd's replay | A buffer of recent changes, or etcd's replay past it | A range that spans unrelated keys |
| F3 a slow reader | Let go to a stream of its own | No other reader | Let go to a stream of its own | Holds back every key |
| F4 one failure, one outcome | Each watch gets the stream's resync or failure | Each stream its own | The same as the first | A failure of one stream ends every watch |

- **One stream per key or prefix, joined while it hasn't passed a watch's revision.** Chosen: watches of one key that
  start together, as a host's nodes do, share a stream, and etcd's own replay serves a watch that starts earlier, so
  the provider keeps no history.
- **One stream per watch.** Rejected: ADR-1051's design, whose cost grows with the watches of each key.
- **One stream per key that keeps recent changes for a late watch.** Rejected: the buffer only saves a late watch's
  replay, which etcd serves from its history, at the cost of memory per key.
- **One stream of every watched key.** Rejected: etcd watches one key or one range per stream, and a range that spans
  the watched keys carries every change between them.

## Consequences

- A host's watches of one key or prefix hold one stream and cost one check per interval, and each late or slow watch
  holds one more.
- A watch that starts after its key's stream delivered a change past the watch's revision, as on a topic busy enough to
  change between a subscriber's read and its watch, reads a stream of its own.
- A shared stream reads ahead of its slowest reader by at most 256 responses, which that reader's queue holds.
- You chose wrong if many watches of one key read streams of their own: then a stream that keeps recent changes for a
  late watch pays for its memory.

## References

- [ADR-1051](1051-etcd-notifications-are-numbered-by-their-topic-keys-version-and-watches-resume-from-the-last-revision-delivered.md),
  whose rule 2 this record amends, and whose rules 5 and 9 the shared stream follows
- [#150](https://github.com/NCodeGroup/Coordination/issues/150): the issue that asks for a stream per key shared by
  its watches
- [etcd: KV API guarantees](https://etcd.io/docs/v3.7/learning/api_guarantees/), read 2026-11-29 for ADR-1051: watch
  events ordered, unique, reliable within the history window and resumable from the last revision received
