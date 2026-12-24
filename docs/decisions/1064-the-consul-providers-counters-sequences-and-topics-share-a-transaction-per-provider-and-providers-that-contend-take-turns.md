# 1064. The Consul provider's counters, sequences and topics share a transaction per provider, and providers that contend take turns

- **Status:** Proposed
- **Date:** 2026-12-24
- **Deciders:** NCode Group
- **Amends:** 1040

## Context

[ADR-1040](1040-the-consul-provider-runs-each-operation-as-one-request-one-transaction-or-a-bounded-loop-of-a-read-and-a-check-and-set.md)
rule 4 makes a counter's increment or batch, a sequence's next number or reservation and a topic's publish a read and a
check-and-set, repeated at most `MaxConflictAttempts` times, 8 by default, while another writer changes the key. Its
consequences name the smell: contention that exhausts the attempts at a consumer's load. The etcd provider met it on
its counters, and
[ADR-1060](1060-the-calls-of-one-etcd-provider-that-add-to-a-counter-or-a-sequence-share-a-transaction-and-providers-that-contend-take-turns.md)
gave the calls of one provider instance a shared transaction and the instances turns. The Consul provider's own
benchmark, [docs/benchmarks/consul.md](../benchmarks/consul.md), measures whether Consul meets it too
([#190](https://github.com/NCodeGroup/Coordination/issues/190)).

**Measured** on 2026-12-24 against one Consul 2.1.1 server and one Consul 2.0.4 server, each with its data in memory, on
a machine of 20 logical processors, 10 seconds a workload:

| Workload | Callers | Consul 2.1: ops/s, errors | Consul 2.0: ops/s, errors |
| --- | ---: | --- | --- |
| `counter`, one provider | 32 | 1,062, 346 | 2,341, 312 |
| `counter-hosts`, four providers | 32 | 1,381, 316 | 2,566, 325 |
| `notification`, one topic | 32 | 792, 372 | 1,736, 338 |
| `counter`, one provider | 8 | 2,689, 29 | 3,528, 43 |
| `counter-hosts`, four providers | 8 | 3,230, 46 | 2,297, 34 |

Every error is `unavailable` after the last attempt, the slowest calls take 500 to 620 ms, and every other workload,
`set-add` among them, fails nothing. So contention alone fails calls on Consul from 8 callers on, as it did on etcd.

The forces are ADR-1060's: no failure without a cause (F1), a hot key that counts at least as fast as one caller alone
(F2), fairness between nodes (F3), one caller's cost unchanged (F4), the contracts of counters, batches, sequences and
notifications (F5), and a writer that dies or pauses holding the others up briefly and never making a count wrong (F6).
Consul differs from etcd in what holds a turn: a session, whose time to live is checked by Consul's servers, in place
of an etcd lease.

## Decision

**The Consul provider takes ADR-1060's design: the calls of one provider instance that write one counter, sequence or
topic go together in its next transaction, and instances that contend for one take turns, so contention alone fails no
call.**

1. **Shared transactions.** ADR-1060 rules 1 to 4 hold for the Consul provider's counters, batches and sequences as
   they do for etcd's, and for its topics: the publishes of one instance that wait for a topic go together in its next
   transaction, each message numbered in the order the publishes came, at most `MessagesPerTopic` messages a
   transaction. The transaction writes the topic's key with its recent messages, as
   [ADR-1043](1043-consul-notifications-keep-a-topics-recent-messages-in-its-key-and-watches-diff-blocking-reads.md)
   has it.
2. **Turns.** An instance whose transaction lost three tries takes a turn, as ADR-1060 rules 5 to 7 have it, held by
   a key under the counter's, sequence's or topic's key that a session of the provider's own locks, in place of rule
   8's lease, so the turn ends when the session ends. The plan that builds it measures the shortest session time to
   live Consul grants and the time a dead holder holds the others up, and records them in this record's References.
3. **What stays.** ADR-1040 rule 4's loop stays for every other operation, a set's add among them, and
   `MaxConflictAttempts` of 3 or less turns turns off, as on etcd.
4. **Until it lands.** The Consul benchmark's test accepts errors in its `counter`, `counter-hosts` and `notification`
   rows, and only in those; the change that builds this record's design requires `0` there as in every other row.

## Options considered

| Force | Shared transactions and turns | More attempts, longer pauses | A lock per key around each call | Shared transactions alone |
| --- | --- | --- | --- | --- |
| F1 no failure without a cause | Met on etcd in every measured load | Only moves the limit | Met | Not across instances |
| F2 throughput | 5 to 30 times the loop's on etcd | Below the loop's | 10 to 26 a second on etcd | Highest |
| F3 fairness | Turns in order | No | Lock order | Some instances starve on etcd |
| F4 one caller's cost | Unchanged | Unchanged | A lock's writes more | Unchanged |

- **Shared transactions and turns.** Chosen: it met every force on etcd, where the same loop failed the same way, and
  one design across the providers keeps their behavior under load alike.
- **More attempts, longer pauses.** Rejected: the failures move to a higher load and the slowest calls grow.
- **A lock per key.** Rejected: ADR-1060 measured it at tens of calls a second.
- **Shared transactions alone.** Rejected: ADR-1060 measured instances that starve without turns.

## Consequences

- Until the design lands, a hot Consul counter, sequence or topic fails some calls as `unavailable` with
  `OutcomeUnknown` false, which a caller may retry.
- The work ports the etcd provider's shared transactions and turns to Consul's transactions and sessions, in a
  follow-up issue of #190.
- You chose wrong if, once built, a Consul counter's turns hold its writers up longer than its callers' timeouts
  because a dead holder's session outlives them. Then a record weighs a count per instance, summed on read.

## References

- [ADR-1040](1040-the-consul-provider-runs-each-operation-as-one-request-one-transaction-or-a-bounded-loop-of-a-read-and-a-check-and-set.md)
  rule 4, the loop
- [ADR-1043](1043-consul-notifications-keep-a-topics-recent-messages-in-its-key-and-watches-diff-blocking-reads.md),
  a topic's key and its recent messages
- [ADR-1060](1060-the-calls-of-one-etcd-provider-that-add-to-a-counter-or-a-sequence-share-a-transaction-and-providers-that-contend-take-turns.md),
  the design this record takes
- A run of `benchmarks/NCode.Coordination.Consul.Benchmarks` on 2026-12-24, [docs/benchmarks/consul.md](../benchmarks/consul.md)
- Issue [#190](https://github.com/NCodeGroup/Coordination/issues/190)
