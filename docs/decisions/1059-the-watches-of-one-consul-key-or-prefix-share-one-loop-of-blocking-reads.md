# 1059. The watches of one Consul key or prefix share one loop of blocking reads

- **Status:** Proposed
- **Date:** 2026-12-23
- **Deciders:** NCode Group
- **Amends:** 1043

## Context

[ADR-1043](1043-consul-notifications-keep-a-topics-recent-messages-in-its-key-and-watches-diff-blocking-reads.md)
rule 2 gives each subscription and each record, membership and election watch a loop of blocking reads of its own, and
leaves sharing one loop per key to a later change. Its consequences name the cost: the reads of a key grow with its
watchers, so N watchers of one key hold N waiting reads and make N reads of each change
([#171](https://github.com/NCodeGroup/Coordination/issues/171)).

The forces:

- **F1. Server load.** The waiting reads a host's watches hold, and the reads each change wakes, grow with the keys
  they watch, not with the watches of each key.
- **F2. Every change a view needs.** Each answer holds the whole state of its key or prefix, so a watch that takes an
  answer past its own index misses nothing its view needs (ADR-1043 rules 2 and 4).
- **F3. A slow reader.** A watch whose subscriber reads slowly never holds back the other watches of its key.
- **F4. One failure, one outcome.** A read that fails reaches each watch that waits on it as it would reach a watch of
  its own.
- **F5. Deadlines.** A watch that holds a deadline on its caller's clock stops waiting at the deadline without cutting
  short the read that the other watches wait on.

What Consul offers: a blocking read answers the latest state once the index passes the one it was given, and keeps no
history (ADR-1043's references).

## Decision

**The watches of one key or prefix in a provider share one loop of blocking reads, which reads while a watch that has
seen its last answer waits, and keeps its last answer. Each watch starts from a consistent read of its own and takes
the loop's last answer when it hasn't seen it and its index is above the watch's own or went backwards. The loop stops
once its last watch leaves.**

1. **One loop per key or prefix.** The provider keeps at most one loop per path and kind of read, a key or a
   recursive prefix. The first watch's consistent read opens it and is its first answer.
2. **Reading.** A watch that has seen the loop's last answer and waits while no read is in flight starts one: the loop
   makes blocking reads from its last answer's index, one at a time, paced and made again after a failure as ADR-1043
   rule 2 says, until an answer's index differs, which it keeps as its last answer. A watch that hasn't seen the last
   answer takes it instead of waiting, and the loop reads again only once a watch that has seen it waits.
3. **Taking an answer.** A watch takes the loop's last answer when it hasn't seen it and its index is above the
   watch's own, or when the loop's index went backwards since the watch last looked, which the watch takes as a
   reset. It passes over an answer at or below its own index, which came before its own read. A watch that joins a
   loop whose last answer is past its own read takes that answer first.
4. **A slow reader.** The loop keeps only its last answer, which holds the whole state, so a watch that reads slowly
   takes the latest answer when it next waits, and no watch queues answers or holds back another.
5. **Failure.** A read that fails other than as `unavailable` fails every watch that waits on it, and a watch that
   waits after it starts another read.
6. **Deadlines.** A watch that holds a deadline stops waiting once the deadline passes on the caller's clock, and the
   loop's read goes on for the other watches and for the watch's next wait.
7. **Closing.** A watch leaves its loop when its stream ends, and the loop cancels its read once its last watch leaves.
8. **Waits.** A wait on a session or a release keeps a blocking read of its own (ADR-1043 rule 7).

This record amends ADR-1043 rule 2, its note that leaves one loop per key to a later change, and its consequence that
each subscription and watch holds its own blocking read; its other rules stand.

## Options considered

| Force | One loop per key or prefix that keeps its last answer | One loop per watch | One loop per key that queues each answer for each watch |
| --- | --- | --- | --- |
| F1 server load | One waiting read per key or prefix | One per watch | One per key or prefix |
| F2 every change a view needs | Each answer holds the whole state | The same | The same |
| F3 a slow reader | Takes the latest answer when it next waits | No other reader | A queue per watch, bounded or growing |
| F4 one failure, one outcome | Each waiting watch gets the read's failure | Each read its own | Each watch gets the failure |
| F5 deadlines | The watch stops waiting; the read goes on | The deadline cuts its own read short | The watch stops waiting |

- **One loop per key or prefix that keeps its last answer.** Chosen: the watches of one key in a provider share one
  waiting read, and since each answer holds the whole state, the last answer is all a watch needs, so the loop keeps no
  queue.
- **One loop per watch.** Rejected: ADR-1043's design, whose reads grow with the watches of each key.
- **One loop per key that queues each answer for each watch.** Rejected: a queue replays states that the latest answer
  supersedes, at a cost in memory per watch;
  [ADR-1056](1056-the-watches-of-one-etcd-key-or-prefix-share-one-stream-while-it-hasnt-passed-their-revision.md)
  queues etcd's responses because each holds changes, not the whole state.

## Consequences

- A host's watches of one key or prefix hold one waiting read, and each change wakes one read.
- A watch that reads slowly may take two changes in one answer, as a watch whose own read answered late does; a record
  watch then delivers them, or one resync, as ADR-1043 rule 4 says.
- A read that a deadline would have cut short stays in flight for the watch's next wait, so a record or election watch
  with a deadline sends no read again for it.
- You chose wrong if the watches of one key need the states between two answers: then a loop that queues each answer
  pays for its memory.

## References

- [ADR-1043](1043-consul-notifications-keep-a-topics-recent-messages-in-its-key-and-watches-diff-blocking-reads.md),
  whose rule 2 this record amends, and whose rules 4, 7 and 8 the loop follows
- [ADR-1056](1056-the-watches-of-one-etcd-key-or-prefix-share-one-stream-while-it-hasnt-passed-their-revision.md), the
  etcd provider's shared streams
- [#171](https://github.com/NCodeGroup/Coordination/issues/171): the issue that asks for one loop per watched key
