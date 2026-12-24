# 1048. The etcd provider runs each operation as one request, or a bounded loop of a read and a conditional transaction

- **Status:** Proposed (amended by 1060 and 1063)
- **Date:** 2026-11-29
- **Deciders:** NCode Group
- **Amends:** 1012

## Context

The etcd provider talks to etcd 3.5 to 3.7 through requests of its own to the JSON gateway
([ADR-1047](1047-the-etcd-provider-speaks-etcds-json-gateway-through-requests-of-its-own-and-can-share-the-hosts-httpclient.md)).
Most of the contracts' operations are several steps that must apply as one:

- A record write that names a revision checks the stored revision, and a write bound to a session checks that the
  session is live
  ([ADR-1014](1014-records-carry-a-keyspace-wide-revision-and-watches-and-transactions-are-written-in-it.md)).
- A lease, semaphore slot, election or claim grant checks the holder and writes the grant, and a release or renewal
  checks that the caller still holds it
  ([ADR-1013](1013-ownership-is-granted-with-a-fencing-token-and-an-owner-token-and-bound-to-a-session-or-a-time-to-live.md)).
- A counter batch of 1 to 16 increments stops after the first that exceeds its limit, a sequence hands out the next
  numbers or reserves a range, and a set refuses a member past its limit of 10,000
  ([ADR-1015](1015-occurrences-fail-closed-windows-align-to-the-epoch-and-notifications-number-each-topics-messages.md)).
- Others are one step, such as reading a record, listing a set's members or keeping a session alive.

The forces:

- **F1. Atomic and isolated.** No other client sees a step's partial effect, and no interleaving breaks a check, which
  the history checker verifies
  ([ADR-1019](1019-concurrent-runs-record-histories-and-a-checker-searches-each-keys-history-for-a-linearization.md)).
- **F2. Outcomes that depend on values read.** An outcome often depends on a value read in the same step, such as a
  stored revision, a counter over its limit or a set's member count.
- **F3. Limits.** A transaction holds 128 compares and 128 operations in each branch, writes a key at most once in a
  branch, and a request is at most 1.5 MiB, all by etcd's defaults.
- **F4. Failures that say whether they took effect**
  ([ADR-1011](1011-an-operation-returns-its-outcome-and-throws-a-coded-failure-that-says-whether-it-may-have-taken-effect.md),
  ADR-1047 rule 5).
- **F5. Round trips.** Each is an HTTP request, and the hot paths are occurrences, counters and renewals.

What etcd offers (read 2026-11-29; sources under References):

- **Transactions.** A `Txn` is a list of compares, a branch of operations for when all of them hold and a branch for
  when one fails. A compare tests one key's version, creation revision, modification revision, value or lease, or, with
  a range end, every key of a range. A branch holds ranges, puts, deletes or a nested `Txn`, and a range in either
  branch answers in the same response. The keys a branch writes are unique, and the response says which branch ran.
- **No increment.** etcd has no operation that adds to a value. A counter is a read and a write that a compare guards.
- **Observed** in a test run on 2026-11-29 against `v3.7.4`, `v3.6.17` and `v3.5.36`:
  - A transaction took 128 compares, and 128 operations in each branch at once. 129 of either got 400 with `code` 3,
    and so did a key written twice in a branch.
  - A value of 1,500,000 bytes was stored, and one of 1,572,864 bytes and a transaction of 24 values of 65,536 bytes
    got 400 with `code` 3. A transaction of 64 such values got 429 with `code` 8 and a gRPC limit of 2,097,152 bytes,
    the request limit plus 512 KiB.
  - Compares of `CREATE` 0 on an absent key, of `LEASE` and of `VALUE` worked, and a nested transaction was accepted,
    on all three releases.

## Decision

**An operation is one request: a range, a put, a delete or one `Txn` whose compares guard its outcomes and whose
failure branch reads why. One whose writes depend on values it reads repeats a read and a conditional `Txn` a bounded
number of times. No request exceeds the server's request limit.**

1. **One request.** Reading a record or a counter, listing, taking a record (a delete with `prev_kv`), resetting a
   counter, clearing or removing from a set, recording an occurrence, creating, swapping or deleting a record, a claim,
   acquiring a lease or leadership, publishing, and a session's keep-alive and close each take one request.
2. **Outcomes in one response.** A `Txn` places its compares first: the session marker's `VERSION` above 0 for a write
   that binds a key to a session
   ([ADR-1050](1050-etcd-sessions-are-leases-that-end-what-they-bind-and-a-grants-fencing-token-is-its-keys-creation-revision.md)
   rule 3), and `CREATE` 0, `MOD`, `VALUE` or `LEASE` for each key whose state it relies on. Its failure branch ranges
   every key whose compare can fail, so the operation tells session ended, conflict, not found, held, full, taken or
   node id taken from the one response, never a second read.
3. **Limits.** A `Txn` holds at most 128 compares and 128 operations in each branch, etcd's default, and writes a key
   at most once in a branch. The provider sums the bytes of each request's keys and values and refuses one above
   `MaxRequestBytes`, 1,572,864 by default as etcd's is, as `limit-exceeded`, known not applied, without sending it.
4. **Read, then conditional `Txn`.** A counter increment or batch, a sequence's next or reservation, a set's add, a
   semaphore's acquire, a membership join, and renewing or releasing a grant read what they change, linearizably, then
   send a `Txn` whose compares name what the read found: `MOD` equal to the revision read, `CREATE` 0 for an absent
   key, or `MOD` below the read's revision plus one over a range. A failed compare repeats the read and the `Txn`, at
   most `MaxConflictAttempts` times, 8 by default and set in the options, waiting before each repeat a random delay of
   up to 10 ms doubled for each attempt so far, at most 200 ms, so contending writers drift apart. After the last, the
   operation throws `unavailable` with `OutcomeUnknown` false, since no attempt applied. An expected refusal is
   returned, never repeated, and a write whose outcome is unknown is never repeated.
5. **One keyspace.** An operation reads and writes the keys of one keyspace only.
6. **The request limit amends ADR-1012 rule 6.** Each limit there holds on etcd alone, but a whole request is bounded
   by the server's request limit: at etcd's default a transaction of 24 values of 65,536 bytes is refused, and 64
   conditions on values and 64 writes of 65,536 bytes, with their keys, take about 8.3 MiB. A host that needs the
   contracts' largest transactions raises etcd's `--max-request-bytes` and `MaxRequestBytes` together, to 10 MiB or
   more; etcd's gRPC limit follows it at 512 KiB above.
7. **Atomicity.** A counter batch of up to 16 is one read of 16 ranges in one `Txn` and one `Txn` of at most 16 compares
   and 16 puts, applied together; a transaction is one `Txn` whatever its keys' partitions. Counters and transactions
   declare `atomicity.across-partitions`
   ([ADR-1012](1012-each-primitive-is-an-interface-whose-operations-are-named-with-the-guarantee-dimensions-they-carry.md)
   rule 4).
8. **Transactions.** Conditions become compares: absent is `CREATE` 0, revision equals is `MOD`, value equals is
   `VALUE`. Each branch's writes become its puts and deletes; a branch that binds records to sessions is a nested `Txn`
   that compares those sessions' markers first and ranges them when one fails, so the result says session ended with
   nothing written (ADR-1014 rule 5). The outcome's revision is the response header's.
9. **Bounded work.** A semaphore's acquire reads its at most 1,024 slots in one range. A set's add of an absent member
   reads the set's count with `count_only` and, below 10,000, sends a `Txn` that compares `MOD` below that read's
   revision plus one over the set's range, so concurrent adds can't pass the limit together; a member's expiry deletes
   it and only lowers the count.

## Options considered

| Force | One `Txn` with reading failure branches, and bounded loops | A read before every conditional write | A lock key per keyspace held around each write | Loop operations declared unsupported |
| --- | --- | --- | --- | --- |
| F1 atomic and isolated | A `Txn` is all or nothing, and its compares pin what the read found | The same compares, after a read | The lock serializes the keyspace's writers | Single requests and transactions only |
| F2 values read | In C#, between the read and the `Txn`, and in the failure branch | In C#, before every write | In C# under the lock | Only what one request decides |
| F3 limits | 128 operations and 1.5 MiB, kept by the provider | Same | Same, with the lock's two writes added | Same as the first |
| F4 failure clarity | A failed compare is known not applied; unknown only after a sent write | Same | A lock lost while the holder is paused | Same as the first |
| F5 round trips | One for an occurrence, a claim, a create or an acquire, two for an increment | Two or more for every write | Two more per operation | One or two |

- **One `Txn` with reading failure branches, and bounded loops.** Chosen: it meets F1 to F5 together, atomic within
  etcd's limits, with every decision in C# that unit tests and the conformance kit reach. Its failure branch hands back
  the reason in one response, so one round trip serves an occurrence, a claim, a create and an acquire, and two serve an
  increment. Its cost is contention: one counter's writers conflict on its revision and repeat, up to the attempts the
  options set.
- **A read before every conditional write.** Rejected: it doubles the round trips of rule 2 for no added safety, since
  the compares of the `Txn` already catch a change between the read and the write.
- **A lock key per keyspace.** Rejected: it adds two writes and a lease to every operation, and a holder that pauses
  stalls its whole keyspace until its lease ends.
- **Loop operations declared unsupported.** Rejected: counters, sequences and semaphores would be missing, and the first
  consumer's rate limits need counters.

## Consequences

- An increment is a read and a `Txn`, and one counter's writers contend, which the benchmark after
  [#76](https://github.com/NCodeGroup/Coordination/issues/76) measures.
- Contention past the limit surfaces as `unavailable` with `OutcomeUnknown` false, so a caller may retry it.
- The largest transactions the contracts allow need an operator's request limit, which a host raises on the server and
  in the options together.
- The transactions are product code: each is built in one place, kept under the limits of rule 3 and tested by the
  conformance kit against real servers, under concurrency and with faults injected.
- You chose wrong if contention exhausts the attempts at a consumer's load. Then a record that supersedes this one
  weighs a lock per key.

## References

- [ADR-1011](1011-an-operation-returns-its-outcome-and-throws-a-coded-failure-that-says-whether-it-may-have-taken-effect.md),
  [ADR-1012](1012-each-primitive-is-an-interface-whose-operations-are-named-with-the-guarantee-dimensions-they-carry.md),
  [ADR-1014](1014-records-carry-a-keyspace-wide-revision-and-watches-and-transactions-are-written-in-it.md),
  [ADR-1015](1015-occurrences-fail-closed-windows-align-to-the-epoch-and-notifications-number-each-topics-messages.md),
  [ADR-1019](1019-concurrent-runs-record-histories-and-a-checker-searches-each-keys-history-for-a-linearization.md),
  [ADR-1023](1023-the-resp-provider-runs-each-operation-as-one-command-or-one-lua-script-and-never-as-a-client-side-transaction.md),
  [ADR-1032](1032-the-postgresql-provider-runs-each-operation-as-one-statement-or-one-short-transaction-of-constant-sql.md)
  and
  [ADR-1040](1040-the-consul-provider-runs-each-operation-as-one-request-one-transaction-or-a-bounded-loop-of-a-read-and-a-check-and-set.md),
  the contracts and the RESP, PostgreSQL and Consul counterparts
- [ADR-1013](1013-ownership-is-granted-with-a-fencing-token-and-an-owner-token-and-bound-to-a-session-or-a-time-to-live.md),
  whose grants the transactions check
- [ADR-1047](1047-the-etcd-provider-speaks-etcds-json-gateway-through-requests-of-its-own-and-can-share-the-hosts-httpclient.md),
  whose seam classifies each failure, and
  [ADR-1049](1049-etcd-state-lives-in-keys-of-escaped-segments-revised-by-the-store-revision-and-expired-by-shared-leases.md)
  and
  [ADR-1050](1050-etcd-sessions-are-leases-that-end-what-they-bind-and-a-grants-fencing-token-is-its-keys-creation-revision.md),
  whose keys and session markers the transactions compare
- [etcd: API reference](https://etcd.io/docs/v3.7/dev-guide/api_reference_v3/), read 2026-11-29: the range, put,
  delete and transaction messages, their compares and `prev_kv`, `count_only` and `range_end`
- [etcd: etcd API](https://etcd.io/docs/v3.7/learning/api/), read 2026-11-29: revisions, and a transaction's If, Then
  and Else branches and its unique keys
- [etcd: System limits](https://etcd.io/docs/v3.7/dev-guide/limit/), read 2026-11-29: the 1.5 MiB request limit set by
  `--max-request-bytes`
- [etcd: Configuration options](https://etcd.io/docs/v3.7/op-guide/configuration/), read 2026-11-29: the defaults of
  `--max-txn-ops` and `--max-request-bytes`
- A test run on 2026-11-29 with `Invoke-WebRequest` and `HttpClient` against `quay.io/coreos/etcd` `v3.7.4`, `v3.6.17`
  and `v3.5.36`, one member each, on Docker Desktop for Windows, Linux engine 29.8.2: the 128 compares and operations
  taken and 129 refused, the key written twice, the values of 1,500,000 and 1,572,864 bytes, the transactions of 24 and
  64 values of 65,536 bytes, and the compares of `CREATE`, `LEASE` and `VALUE` and the nested transaction
- Issues [#76](https://github.com/NCodeGroup/Coordination/issues/76) and
  [#70](https://github.com/NCodeGroup/Coordination/issues/70)
