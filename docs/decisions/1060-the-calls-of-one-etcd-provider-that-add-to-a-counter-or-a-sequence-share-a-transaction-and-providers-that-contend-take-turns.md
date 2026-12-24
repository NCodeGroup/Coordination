# 1060. The calls of one etcd provider that add to a counter or a sequence share a transaction, and providers that contend take turns

- **Status:** Proposed (amended by 1063)
- **Date:** 2026-12-23
- **Deciders:** NCode Group
- **Amends:** 1048

## Context

[ADR-1048](1048-the-etcd-provider-runs-each-operation-as-one-request-or-a-bounded-loop-of-a-read-and-a-conditional-transaction.md)
rule 4 makes a counter's increment and a sequence's next number a read and a conditional transaction, repeated at most
8 times by default while another writer changes the key. Its consequences name the smell: contention that exhausts the
attempts at a consumer's load. A rate limit's hot counter is that load, and it exhausts them. With 32 callers on one
counter, one call in twenty fails as `unavailable`, though no server failed
([#162](https://github.com/NCodeGroup/Coordination/issues/162)).

The forces:

- **F1. No failure without a cause.** Contention alone never fails a call, whatever the callers on a node and the nodes
  on a counter.
- **F2. Throughput.** A hot counter counts at least as fast as one caller alone does.
- **F3. Fairness.** Every node's calls complete, and a node that is farther from etcd is never starved.
- **F4. The cost without contention.** One caller's increment stays a read and a transaction.
- **F5. The contracts.** A batch is atomic, stops after its first increment past its limit and applies nothing on an
  overflow; a sequence never repeats a number; a read counts every increment that completed; a counter ends with the
  time to live of the increment that created it
  ([ADR-1015](1015-occurrences-fail-closed-windows-align-to-the-epoch-and-notifications-number-each-topics-messages.md)
  rules 4 and 5).
- **F6. A writer that dies or pauses** holds the others up for seconds at most, and never makes a count wrong.

What etcd offers: a compare over a range, so one compare tells whether any key is under a prefix; ranges after the puts
of one transaction see the puts; a transaction creates its keys at one revision; the shortest lease is 2 seconds
(references).

**Measured** on 2026-12-23 against one etcd 3.7 member on a machine of 4 logical processors, with a load tool that runs
several provider instances against one counter, 5 seconds a run. Each cell is the increments a second over all
instances, the share of calls that failed and the longest call. Every run's final count was the number of increments
that succeeded.

| Load | A loop per call (ADR-1048) | A lock held for each increment | Shared transactions alone | Shared transactions and turns |
| --- | --- | --- | --- | --- |
| 1 instance, 1 caller | 723, 0%, 12 ms | - | - | 609, 0%, 16 ms |
| 1 instance, 32 callers | 677, 5%, 559 ms | 10 to 26, 0%, over 2 s | 17,492, 0%, 8 ms | 20,173, 0%, 17 ms |
| 4 instances, 1 caller each | 570, 0.3%, 348 ms | - | - | 524, 0%, 88 ms |
| 4 instances, 8 callers each | 576, 6%, 552 ms | 12, 0%, over 2 s | some instances starve | 3,462, 0%, 141 ms |
| 8 instances, 8 callers each | 489, 15%, 567 ms | - | three instances fail every call | 2,694, 0%, 145 ms |
| 2 instances, 8 callers each, one 4 ms farther | 581, and 1 on the far one, 96% of whose calls fail | - | - | 3,221, of which 272 on the far one, 0%, 125 ms |
| 16 instances, 4 callers each | 403, 17%, 637 ms | - | - | 458, 0%, 215 ms |

## Decision

**The calls of one provider instance that add to one counter or sequence go together: while a transaction writes the
key, the calls that come wait, and the next transaction applies them all. Instances contend for the key only through
those transactions, and one that loses 3 attempts takes a turn in a queue that etcd keeps, during which no other
instance writes the key.**

1. **Shared transactions.** Calls that share a key and wait for it form one group, applied in the order they came, each
   to the sums the calls before it leave, exactly as if each ran alone: each call gets its own counts, its own limit
   and its own overflow, and a call that applies nothing changes nothing for the next. A batch joins a group with all its
   keys, a call never passes an earlier one that waits for one of its keys, and calls that share no key run side by
   side. A group holds at most 42 keys, a third of a transaction's 128 operations, and at most `MaxRequestBytes`.
2. **One read, or none.** A group reads its keys in one transaction, unless the group before it left their counts and
   revisions known, and then writes at once. Each write compares every key that its results rest on, so a count that
   another instance changed never passes, and its failure branch reads the keys again. A group that has nothing to
   write, since each of its calls overflows, decides on a fresh read.
3. **Cancellation.** A call canceled while it waits adds nothing. One canceled while its group runs ends its own wait
   and leaves the group to finish, since other calls are in it: whether it was added is unknown to its caller, as for
   any canceled write.
4. **Failure.** A group's failure is each of its calls' failure, with its code and its `OutcomeUnknown`, and the next
   group reads its keys again. A write whose outcome is unknown is never repeated (ADR-1048 rule 4).
5. **Turns.** A group's first 3 attempts write on condition that no turn waits for its keys. Each later one, within
   `MaxConflictAttempts`, first takes a turn, so an operator who sets 3 or fewer attempts turns the queue off.
6. **The queue.** A turn is a key under each of the group's keys, `<key>_t<token>/` with a random token, created in one
   transaction. The turns under a key come in the order of their creation revisions, and since one revision creates all
   of a turn's keys, the order is the same under every key, and two groups that share several keys never wait for each
   other. A turn has come when no earlier turn is under any of its keys. Its write compares its own turn's keys and its
   counts, and deletes the turn with the write, so a turn that ended writes nothing.
7. **Waiting.** A group looks at the turns and the counts in one read, and waits before the next look a random time of
   up to 3 ms for each earlier turn, at most 200 ms. The look that finds its turn holds the counts, so the write
   follows at once. A wait is bounded by the request timeout, and then fails as `unavailable`, known not applied.
8. **A holder that dies.** A turn's keys are attached to a lease of 2 seconds, the shortest etcd grants, that nothing
   renews. A group that ends without a write deletes its turn. One whose turn ended while it waited takes another at
   the end of the queue.

A semaphore's acquire, a set's add, a membership's join and a grant's renewal keep ADR-1048 rule 4's loop. Of those only
the adds to one set contend as a counter's increments do, since each compares the whole set to keep its limit: 32
callers that add to one set from one provider lose 14% of their adds on the same machine. A turn can't be a key under a
set, whose own keys are its members, so a set needs a decision of its own.

## Options considered

| Force | Shared transactions and turns | A lock per key around each call | Shared transactions alone | A count per instance, summed on read | More attempts, longer pauses |
| --- | --- | --- | --- | --- | --- |
| F1 no failure without a cause | Met: no failure in any measured load | Met | Not across instances | Met | Only moves the limit |
| F2 throughput | 5 to 30 times the loop's from 8 callers an instance, and about the loop's with up to 4 | 10 to 26 a second | Highest | Highest: no two instances write one key | Below the loop's |
| F3 fairness | The queue's order | The lock's order | The fastest instance starves the rest | No contention | None |
| F4 without contention | A read and a transaction | A lease, a lock, a read, a write and a release | A read and a transaction | A read of every instance's key and a transaction | A read and a transaction |
| F5 contracts | One key holds the count | One key holds the count | One key holds the count | A limit, a batch and a sequence need every instance's key unchanged, so they contend again | One key holds the count |
| F6 a writer that dies | 2 seconds, only when it holds a turn | The lock's lease, on every key it holds | Nothing held | Nothing held, but its key stays until the counter ends | Nothing held |

- **Shared transactions and turns.** Chosen: the two halves answer the two places that callers meet. In one process,
  memory orders the calls and one transaction carries them all, so a node's callers never contend with each other, and
  a hotter counter only makes the transactions fuller. Across processes, only etcd can order them, and the queue does so
  only once attempts are lost, so the common case pays one more compare.
- **A lock per key around each call.** Rejected: it is the option ADR-1048 names, and it is fair and never fails, but
  each increment pays the lock's grant, its hand-over and its release, and one counter counts 10 to 26 a second. The
  queue is that lock, taken only under contention, handed over by the write itself and held for a whole group.
- **Shared transactions alone.** Rejected: the instance that has just written knows the count and writes again before
  the others have read it, so on 8 instances three fail every call.
- **A count per instance.** Rejected: an increment that must stop at a limit rests on the whole sum, and a sequence's
  number is the whole sum, so each write compares every instance's key and contends as before, while a counter grows a
  key for each instance that ever wrote it, and a reset has to delete them all at once.
- **More attempts and longer pauses.** Rejected: no number of attempts orders the writers, so a far or slow instance
  starves at any setting.
- **A turn on the first attempt, or after another number of lost attempts, and waiting by a watch.** Measured and
  rejected: a turn on every write costs two more requests where no one contends; turns after 1, 2 or 4 attempts raise
  the longest call or lower the throughput; and a watch that starts at the queue's revision reports the hand-over 25 to
  50 ms late, where the look takes a few.

## Consequences

- One hot counter counts thousands of increments a second from 8 callers an instance: 2,694 to 20,173 in the last column
  of the table under [Context](#context), measured on 2026-12-23, where contention alone failed no call. The benchmark's
  `counter` and `counter-hosts` workloads hold that: neither may report an error.
- A turn is a hand-over between processes, so a counter that many nodes write with few callers each counts about as fast
  as a loop per call does, each node its share. In the same table, measured on 2026-12-23, 4 instances of 1 caller each
  count 524 a second against the loop's 570, and 16 instances of 4 callers each count 458 against its 403.
- A process that dies while it holds a turn stops the other writers of that turn's keys for up to 2 seconds and etcd's
  delay in ending a lease; readers never wait. `unavailable` from the queue means that turns did not move for a whole
  request timeout, which is a fault to look at and not a load.
- A failure reaches every call of a group, so one failed request fails as many calls as waited together.
- An increment's requests belong to the trace of the first call of its group, not to that of each call.
- A counter's or a sequence's turns are keys under it, so an operator who lists a hot counter's keys sees them come and
  go. They hold no state: deleting one makes its group take another.
- You chose wrong if counters that many nodes write with few callers each run above a few hundred increments a second.
  Then a record weighs giving each node a share of a limit to hand out on its own, which changes what a limit means.

## References

- [ADR-1015](1015-occurrences-fail-closed-windows-align-to-the-epoch-and-notifications-number-each-topics-messages.md)
  rules 4 and 5, what a counter, a batch and a sequence promise
- [ADR-1048](1048-the-etcd-provider-runs-each-operation-as-one-request-or-a-bounded-loop-of-a-read-and-a-conditional-transaction.md)
  rules 2 to 4, the compares, the limits and the loop, and
  [ADR-1049](1049-etcd-state-lives-in-keys-of-escaped-segments-revised-by-the-store-revision-and-expired-by-shared-leases.md)
  rules 1 and 6, a primitive's own keys and the 2-second floor
- [ADR-1061](1061-the-etcd-provider-logs-a-cleanup-that-fails-with-ids-from-its-band.md), the entry for a turn that
  could not be deleted
- [The etcd provider's benchmark](../benchmarks/etcd.md), its `counter` and `counter-hosts` workloads
- [etcd: etcd API](https://etcd.io/docs/v3.7/learning/api/), read 2026-11-29 for ADR-1048: revisions, transactions,
  compares over a range and leases
- A test run on 2026-12-23 with `curl` and a load tool on the provider's code against `quay.io/coreos/etcd` `v3.7.4` and
  `v3.5.36`, one member each with its data in memory, on a Linux machine of 4 logical processors with Docker engine
  29.10.1: the table above, whose etcd 3.5 runs agree with its etcd 3.7 ones, ranges that see the puts before them, and
  a transaction whose put names an ended lease failing whole
- Issue [#162](https://github.com/NCodeGroup/Coordination/issues/162)
