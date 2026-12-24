# 1063. An etcd set's add compares only the creation of the set's members

- **Status:** Proposed
- **Date:** 2026-12-24
- **Deciders:** NCode Group
- **Amends:** 1048 and 1060

## Context

[ADR-1048](1048-the-etcd-provider-runs-each-operation-as-one-request-or-a-bounded-loop-of-a-read-and-a-conditional-transaction.md)
rule 9 has a set's add of an absent member count the set's members with `count_only`, then send a `Txn` that compares
`MOD` below that count's revision plus one over the set's range, so concurrent adds can't pass the 10,000-member limit
together. A failed compare repeats the count and the `Txn`, at most `MaxConflictAttempts` times (rule 4).
[ADR-1060](1060-the-calls-of-one-etcd-provider-that-add-to-a-counter-or-a-sequence-share-a-transaction-and-providers-that-contend-take-turns.md)
gives a hot counter shared transactions and turns, and leaves a hot set to a decision of its own
([#188](https://github.com/NCodeGroup/Coordination/issues/188)).

The forces:

- **F1. The limit holds.** No set ever holds more than 10,000 live members, however many callers add at once.
- **F2. No failure without a cause.** Contention alone doesn't fail an add.
- **F3. The cost without contention.** An add stays a count and a transaction.
- **F4. Fairness.** A new member's add completes beside the adds of members that are present.

**Measured** with the etcd benchmark's `set-add` and `set-add-hosts` workloads, in which 32 callers each add a member
of their own to one set again and again, as nodes that announce themselves at each heartbeat do
([the benchmark](../benchmarks/etcd.md#a-sets-adds)). A compare of `MOD` fails adds from contention alone: an add of a
member that is present replaces it, which raises its `MOD`, so a new member's compare keeps failing while the present
members' adds go on. A compare of `CREATE` fails none of them.

What etcd offers ([the etcd API](https://etcd.io/docs/v3.7/learning/api/)): a put to a present key keeps its `create_revision`, and a key deleted and put again takes a new one
([docs/provenance.md](../provenance.md), T5 of the etcd test run of 2026-11-29); a compare over a range holds when
every key of the range meets it, and when the range is empty.

## Decision

**A set's add of an absent member compares `CREATE` below the count's revision plus one over the set's range: it holds
while no member was created since the count, whatever was replaced, removed or expired.**

1. **The compare.** `EtcdCompares.NoneCreatedSince` builds the compare `CREATE` `LESS` than the count's revision plus
   one over the set's range, which amends the compare of ADR-1048 rule 9. The rest of rule 9 and rule 4's loop stand.
2. **Why the limit holds.** Only a member created since the count can raise the count above the one read: a replace
   keeps its creation revision, and a removal or an expiry lowers the count. A member deleted and added again since the
   count has a new creation revision, so its add counts again.
3. **Sets keep the loop.** A replace of a present member doesn't conflict with an add, so the adds that contend are
   those of members new at the same moment, and a set takes no shared transaction or turn, which answers ADR-1060's
   last paragraph of its Decision.

## Options considered

| Concern | Compare `CREATE` | Compare `MOD` | Shared transactions and turns (ADR-1060) | More attempts |
| --- | --- | --- | --- | --- |
| F1 the limit | Holds | Holds | Holds | Holds |
| F2 no failure from contention | No failure in the benchmark | Fails from contention alone | Holds, by design | Only moves the limit |
| F3 cost alone | A count and a transaction | A count and a transaction | A count and a transaction | The same |
| F4 fairness | New members complete | New members starve | Fair, through turns | New members starve longer |
| Code | One compare | None | A turn can't be a key under a set, whose keys are its members | An option |

- **Compare `CREATE`.** Chosen: it compares exactly what can break the limit, and it changes one compare.
- **Compare `MOD`.** Rejected: a replace of a present member fails every concurrent new member's add.
- **Shared transactions and turns.** Rejected: once replaces don't conflict, nothing is left for them to fix in the
  benchmark's loads, and a set's keyspace has no room for a turn's keys.
- **More attempts.** Rejected: the starved add starves through any number of attempts while the present members go on.

## Consequences

- The benchmark's `set-add` and `set-add-hosts` workloads fail no add on either etcd version, and it records their
  rates and latencies ([the benchmark](../benchmarks/etcd.md#a-sets-adds)).
- Many members that are new at the same moment still contend, one creation failing the others' compares, as the increments of a
  counter contend (ADR-1060).
- You chose wrong if a load that adds many distinct new members to one set at once exhausts its attempts. Then a
  record weighs a shared transaction for a set's adds.

## References

- [ADR-1048](1048-the-etcd-provider-runs-each-operation-as-one-request-or-a-bounded-loop-of-a-read-and-a-conditional-transaction.md)
  rules 4 and 9, the loop and the set's limit
- [ADR-1060](1060-the-calls-of-one-etcd-provider-that-add-to-a-counter-or-a-sequence-share-a-transaction-and-providers-that-contend-take-turns.md),
  the hot counter and the set it left open
- [docs/provenance.md](../provenance.md), the etcd test run of 2026-11-29, T5: a put keeps a key's `create_revision`
- [etcd: etcd API](https://etcd.io/docs/v3.7/learning/api/), read 2026-11-29 for ADR-1048: the compares over a range and
  their holding on an empty one, which the Context's last paragraph relies on
- A run of `benchmarks/NCode.Coordination.Etcd.Benchmarks` on 2026-12-24,
  [docs/benchmarks/etcd.md](../benchmarks/etcd.md)
- Issue [#188](https://github.com/NCodeGroup/Coordination/issues/188)
