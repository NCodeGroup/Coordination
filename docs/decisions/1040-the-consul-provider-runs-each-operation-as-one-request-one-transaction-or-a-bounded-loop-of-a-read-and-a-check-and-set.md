# 1040. The Consul provider runs each operation as one request, one transaction or a bounded loop of a read and a check-and-set

- **Status:** Proposed (amended by 1064)
- **Date:** 2026-11-29
- **Deciders:** NCode Group

## Context

The Consul provider talks to Consul 2.0 and later through requests of its own
([ADR-1039](1039-the-consul-provider-speaks-consuls-http-api-through-requests-of-its-own-and-can-share-the-hosts-httpclient.md)).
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
- Others are one step, such as reading a record, listing a set's members or renewing a session.

The forces:

- **F1. Atomic and isolated.** No other client sees a step's partial effect, and no interleaving breaks a check, which
  the history checker verifies
  ([ADR-1019](1019-concurrent-runs-record-histories-and-a-checker-searches-each-keys-history-for-a-linearization.md)).
- **F2. Outcomes that depend on values read.** An outcome often depends on a value read in the same step, such as a
  stored revision, a counter over its limit or a set's member count.
- **F3. No code of the provider's on the server.** Consul runs none, and the checks of a transaction compare an index, a
  session or the existence of a key, never a value.
- **F4. Limits.** A transaction holds a documented 64 operations, a server accepts more, and a request body and a
  value are bounded to 512 KB.
- **F5. Failures that say whether they took effect**
  ([ADR-1011](1011-an-operation-returns-its-outcome-and-throws-a-coded-failure-that-says-whether-it-may-have-taken-effect.md),
  ADR-1039 rule 4).
- **F6. Round trips.** Each is an HTTP request, and the hot paths are occurrences, counters and renewals.

What Consul offers (read 2026-11-29; sources under References):

- **Single requests.** A key-value `PUT` with `cas=0` writes only an absent key, with `cas=N` only a key whose
  `ModifyIndex` is N, and with `acquire` locks the key for a live session. It answers `true` or `false`. A recursive
  read answers every key under a prefix, and a write without `acquire` goes ahead over another session's lock.
- **Transactions.** `/v1/txn` applies up to 64 operations, all or nothing, and answers 200 when it applied them and 409,
  with each failed operation's index and a message, when it rolled them back. Its key-value verbs are `set`, `cas`,
  `lock`, `unlock`, `get`, `get-or-empty`, `get-tree`, `check-index`, `check-session`, `check-not-exists`, `delete`,
  `delete-tree` and `delete-cas`. A result gives each written key's indexes, and a read-only transaction takes
  `?consistent`. The server's `txn_max_req_len` is 512 KB by default.
- **Observed** in a test run on 2026-11-29 against `hashicorp/consul:2.0.4` and `2.1.0`:
  - A write transaction gave all its keys one `ModifyIndex`, and a 409 listed every failed operation. A write refused
    for a permission in one operation answered 409 as well.
  - Both versions took 128 operations in one transaction and refused 129 with 413, though the documentation says 64.
    A value of 524,289 bytes got 413.
  - Once a session whose behavior is `delete` was destroyed, a transaction `lock` with it answered 409 and
    `check-session` on one of its keys 409, while a key-value `acquire` answered 500.
  - A `delete-cas` and a `set` of one key in one transaction gave the key a `CreateIndex` equal to the transaction's
    index.
  - A read-only transaction took `?consistent`.
- **Observed** in a test run on 2026-12-22 against `hashicorp/consul:2.1.1`: a transaction's `delete-cas` of a key that
  was absent, or deleted since its index was read, applied, and its `check-index` of an absent key answered 409.

## Decision

**An operation that one key-value request does runs as that request. Every other operation is one `/v1/txn` request of
checks, then writes, built from what a read before it found, and one whose writes depend on values it reads repeats
that read and transaction a bounded number of times. Expected outcomes come from the checks a transaction carries.
Transactions are declared unsupported.**

1. **One request when one does it.** Reading a record or a counter, listing records or a set's members, resetting a
   counter, and renewing or closing a session each take one request, and waiting on a session repeats one blocking read
   of its info until it is gone (ADR-1042 rule 2).
2. **One transaction otherwise.** A transaction places its checks first: `check-session` on the session's marker key
   ([ADR-1042](1042-consul-sessions-delete-what-they-hold-when-they-end-and-a-grants-fencing-token-is-its-keys-creation-index.md))
   for any write that binds a key to a session, and `check-not-exists` or `check-index` for each key whose state it
   relies on. A `delete-cas` applies to a key that is already gone, so a delete that relies on the key being there
   follows a `check-index` of it. Then come its writes, `set`, `lock`, `unlock`, `delete`, `delete-cas` and
   `delete-tree`, with the expiry index entries of
   [ADR-1041](1041-consul-state-lives-in-kv-paths-of-escaped-segments-revised-by-consuls-index-and-expired-on-the-callers-clock.md)
   rule 7. It holds at most 64 operations, the documented limit, whatever a server accepts, and its body stays under
   512 KB.
3. **Outcomes from checks.** Each check the provider places guards one expected outcome, such as session ended,
   conflict, not found, held, full, taken or node id taken. A 409 names every failed operation by its index, and the
   operation returns the outcome of the first failed check; the provider never reads the message. When only a write
   failed, after every check before it passed, the provider reads that key with the same token: a 403 makes it
   `access-denied`, and otherwise a holder or a lock delay refused the lock, which is the operation's held outcome
   (ADR-1042 rule 1).
4. **Read, then check-and-set.** Creating over an expired key, a compare-and-swap, a compare-and-delete, a take, a
   counter increment or batch, a sequence's next or reservation, a set's add or remove, acquiring, renewing or
   releasing a lease, slot or leadership, a membership join and publishing a notification read what they change, then
   send a transaction whose `check-index` or `check-not-exists` names what the read found. A 409 on those checks
   repeats the read and the transaction, at most `MaxConflictAttempts` times, 8 by default and set in the options.
   Before each repeat it waits a random delay of up to 10 ms doubled for each attempt so far, at most 200 ms, so
   contending writers drift apart. After the last, the operation throws `unavailable` with `OutcomeUnknown` false,
   since no attempt applied. An expected refusal is returned, never repeated, and a write whose outcome is unknown is
   never repeated. A 429 from the rate limiter is never repeated either: the operation throws `unavailable`, known not
   applied, and the caller paces its retry against a limit it shares with other clients (ADR-1039 rule 4).
5. **One keyspace.** An operation reads and writes the keys of one keyspace only.
6. **The caller's clock once.** Each attempt reads the provider's `TimeProvider` once, before it sends, and uses that
   instant for every deadline and expiry check in it (ADR-1041 rule 6).
7. **Atomicity.** A counter batch of up to 16 counters is one transaction of at most 49 operations, a check and a write
   for each counter, an expiry entry for each counter it creates or replaces, and the keyspace's registration, applied
   together whatever their partitions, so counters declare `atomicity.across-partitions`
   ([ADR-1012](1012-each-primitive-is-an-interface-whose-operations-are-named-with-the-guarantee-dimensions-they-carry.md)
   rule 4).
8. **Transactions unsupported.** `ITransactionService` is declared unsupported with ADR-1014 rule 5's reason: Consul
   compares no values and has no else branch. Pinning a read's indexes would take up to 64 conditions plus 64 writes,
   128 operations, twice the documented limit, and 64 values of 65,536 bytes exceed the 512 KB a request carries.
9. **Bounded work.** A semaphore's acquire reads its capacity and at most 1,024 slots in one recursive read of
   `_m/<resource>/_` (ADR-1042 rule 6). A set keeps its member count in its own key and each member at
   `<set path>_/<member segment>/`: listing its members is one recursive read of `<set path>_/`, clearing it is one
   transaction of a `delete-tree` of `<set path>_/` and a `delete` of its count key, add and remove touch the count and
   one member, and the sweep lowers the count in the transaction that removes an expired member. The count includes
   members past their deadline until the sweep removes them, so an add that finds it at 10,000 reads the members in one
   recursive read of `<set path>_/`, and when one is past its deadline on the caller's clock, deletes that member
   after a `check-index` of it in the transaction that adds its own, leaving the count as it is and the deleted
   member's expiry entry to the sweep (ADR-1041 rule 7); only 10,000 live members fail the add as `limit-exceeded`.

## Options considered

| Force | Transactions and bounded loops | Single key-value requests | A lock key per keyspace held around each write | Loop operations declared unsupported |
| --- | --- | --- | --- | --- |
| F1 atomic and isolated | A transaction is all or nothing, and its checks pin what the read found | One key per request | The lock serializes the keyspace's writers | Single requests and transactions only |
| F2 values read | In C#, between the read and the transaction | None | In C# under the lock | Only what one request decides |
| F3 no server code | Checks of index, session and existence | Index only, through `cas` | Same as transactions | Same as transactions |
| F4 limits | 64 operations and 512 KB, kept by the provider | Nothing to exceed | Same, with the lock's two writes added | Same as transactions |
| F5 failure clarity | A failed check is known not applied; unknown only after a sent write | Same | A lock lost while the holder is paused | Same as transactions |
| F6 round trips | One for an absent occurrence or a claim, two for an increment | One | Two more per operation | One or two |

- **Transactions and bounded loops.** Chosen: it meets F1, F2, F3, F5 and F6 together, atomic within Consul's limits,
  with every decision in C# that unit tests and the conformance kit reach. Its cost is contention: one counter's
  writers conflict on its index and repeat, up to the attempts the options set.
- **Single key-value requests.** Rejected as the general rule: a counter batch, and a grant with its marker check and
  an expiry entry, each span keys, and no single request writes several keys together.
- **A lock key per keyspace.** Rejected: it adds two writes to every operation, a session's 10-second minimum TTL and
  its lock delay bound how soon a lock held by an ended session returns, and a holder that pauses stalls its whole
  keyspace until its session ends.
- **Loop operations declared unsupported.** Rejected: counters, sequences and semaphores would be missing, and the
  first consumer's rate limits need counters.

## Consequences

- An increment is a read and a transaction, and one counter's writers contend, which the benchmark after
  [#84](https://github.com/NCodeGroup/Coordination/issues/84) measures.
- Contention past the limit surfaces as `unavailable` with `OutcomeUnknown` false, so a caller may retry it.
- A feature that requires transactions binds another provider
  ([ADR-1016](1016-a-host-binds-providers-by-primitive-and-keyspace-and-its-start-fails-on-every-requirement-a-binding-cannot-keep.md)).
- The transactions are product code: each is built in one place, kept under the limits of rule 2 and tested by the
  conformance kit against real servers, under concurrency and with faults injected.
- You chose wrong if contention exhausts the attempts at a consumer's load. Then a record that supersedes this one
  weighs a lock per key or a larger limit.

## References

- [ADR-1011](1011-an-operation-returns-its-outcome-and-throws-a-coded-failure-that-says-whether-it-may-have-taken-effect.md),
  [ADR-1012](1012-each-primitive-is-an-interface-whose-operations-are-named-with-the-guarantee-dimensions-they-carry.md),
  [ADR-1013](1013-ownership-is-granted-with-a-fencing-token-and-an-owner-token-and-bound-to-a-session-or-a-time-to-live.md),
  [ADR-1014](1014-records-carry-a-keyspace-wide-revision-and-watches-and-transactions-are-written-in-it.md),
  [ADR-1015](1015-occurrences-fail-closed-windows-align-to-the-epoch-and-notifications-number-each-topics-messages.md),
  [ADR-1016](1016-a-host-binds-providers-by-primitive-and-keyspace-and-its-start-fails-on-every-requirement-a-binding-cannot-keep.md),
  [ADR-1019](1019-concurrent-runs-record-histories-and-a-checker-searches-each-keys-history-for-a-linearization.md),
  [ADR-1023](1023-the-resp-provider-runs-each-operation-as-one-command-or-one-lua-script-and-never-as-a-client-side-transaction.md)
  and
  [ADR-1032](1032-the-postgresql-provider-runs-each-operation-as-one-statement-or-one-short-transaction-of-constant-sql.md),
  the RESP and PostgreSQL counterparts
- [ADR-1039](1039-the-consul-provider-speaks-consuls-http-api-through-requests-of-its-own-and-can-share-the-hosts-httpclient.md),
  whose seam classifies each failure, and
  [ADR-1041](1041-consul-state-lives-in-kv-paths-of-escaped-segments-revised-by-consuls-index-and-expired-on-the-callers-clock.md)
  and
  [ADR-1042](1042-consul-sessions-delete-what-they-hold-when-they-end-and-a-grants-fencing-token-is-its-keys-creation-index.md),
  whose keys and session markers the transactions check
- [Consul: KV store HTTP API](https://developer.hashicorp.com/consul/api-docs/kv), read 2026-11-29: `cas`, `acquire`,
  the `true` and `false` answers, recursive reads, the value size and the lock a write without `acquire` ignores
- [Consul: Transactions HTTP API](https://developer.hashicorp.com/consul/api-docs/txn), read 2026-11-29: all or
  nothing, 200 and 409, the 64-operation limit, the key-value verbs, the results' indexes and `?consistent`
- [Consul: Consistency modes](https://developer.hashicorp.com/consul/api-docs/features/consistency), read 2026-11-29:
  `default`, `consistent` and `stale`
- [Consul: Agent configuration](https://developer.hashicorp.com/consul/docs/reference/agent/configuration-file/general),
  read 2026-11-29: `kv_max_value_size` and `txn_max_req_len`
- A test run on 2026-11-29 with `Invoke-WebRequest` against `hashicorp/consul:2.1.0` and `2.0.4`, one server each, on
  Docker Desktop for Windows: a write transaction's one `ModifyIndex`, the 409 that lists every failed operation and
  the one a permission refusal gives, the 128 operations taken and 129 refused, the 524,289-byte value, the ended
  session's refusals, the `delete-cas` and `set` of one key and the read-only transaction's `?consistent`
- Issues [#77](https://github.com/NCodeGroup/Coordination/issues/77) and
  [#78](https://github.com/NCodeGroup/Coordination/issues/78)
