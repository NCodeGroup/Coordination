# 1042. Consul sessions delete what they hold when they end, and a grant's fencing token is its key's creation index

- **Status:** Proposed
- **Date:** 2026-11-29
- **Deciders:** NCode Group
- **Amends:** 1013

## Context

[ADR-1013](1013-ownership-is-granted-with-a-fencing-token-and-an-owner-token-and-bound-to-a-session-or-a-time-to-live.md)
gives sessions, membership, leases, semaphores, elections and claims their operations. A session's end ends everything
bound to it, and every grant carries a fencing token greater than every earlier grant of its resource. Its rule 3 names
Consul's fencing token as the key's `LockIndex`.
[ADR-1012](1012-each-primitive-is-an-interface-whose-operations-are-named-with-the-guarantee-dimensions-they-carry.md)
rule 5 lets a provider honor extensions of its own such as `consul.lock-delay`. The Consul provider's operations are
requests and transactions
([ADR-1040](1040-the-consul-provider-runs-each-operation-as-one-request-one-transaction-or-a-bounded-loop-of-a-read-and-a-check-and-set.md)),
and its keys are paths of escaped segments
([ADR-1041](1041-consul-state-lives-in-kv-paths-of-escaped-segments-revised-by-consuls-index-and-expired-on-the-callers-clock.md)).
It has to decide what a session is, what binds to it and what a fencing token is.

The forces:

- **F1. What is bound ends with its session.** A member, a session-bound grant and a session-bound record are absent
  once their session has ended, and a watch sees it
  ([ADR-1004](1004-a-node-holds-a-session-that-binds-its-leases-and-membership-and-every-lease-grant-carries-a-fencing-token.md)).
- **F2. A fencing token above every earlier grant.** The token of a grant is greater than every earlier grant's of the
  same resource, even after the resource's state was deleted (ADR-1013 rule 3).
- **F3. A holder's conservative view.** A holder treats its grant as lost at a local deadline, shortened for drift, and
  relies on the fencing token when a pause outlasts it
  ([ADR-1008](1008-expiry-is-a-duration-on-the-providers-declared-clock-and-an-instant-becomes-one-at-the-caller-with-an-allowance-for-skew.md)
  rule 6,
  [ADR-1018](1018-a-holders-local-deadline-starts-before-its-request-and-ends-an-allowance-for-drift-before-the-time-to-live.md)).
- **F4. One round trip per grant.** A grant is one transaction, never a session request before each write.
- **F5. Tests that finish.** The conformance kit's expiry tests use times to live of 2 seconds, and advance the
  conformance target's clock 1 and 2 seconds
  ([ADR-1017](1017-the-conformance-kit-is-a-set-of-xunit-contract-classes-a-providers-tests-derive-from.md),
  `src/NCode.Coordination.Testing/ProviderContractTests.cs`).

What Consul offers (read 2026-11-29; sources under References):

- **Sessions.** A session has a time to live of 10 to 86,400 seconds, a `Node` (the agent's), `NodeChecks` (such as
  `serfHealth`), a `Behavior` of `release` or `delete`, and a `LockDelay` of 15 seconds by default and 0 to 60 seconds
  in all, where 0 disables it. Destroying a session is idempotent, and a read of its info answers `[]` once it is
  absent, and may block. A renewal may return a longer time to live under load.
- **When a session ends.** A session ends when its node is deregistered, one of its checks fails, it is destroyed or its
  time to live passes. The time to live is a lower bound: the end may come up to twice it late, and the time restarts on
  a leader failover. A session with no health checks never ends on a false report of its node's failure, and so
  outlives a failed holder until its time to live passes. The `delete` behavior deletes the keys the session holds.
- **Locks.** A key-value write with `acquire` locks the key for a live session, and a write without it goes ahead over
  another session's lock. An entry counts its acquisitions in `LockIndex`. A transaction has the verbs `lock`, `unlock`,
  `check-session`, `check-not-exists`, `check-index`, `delete-cas` and `set`, and gives each key it wrote its indexes.
- **Observed** in a test run on 2026-11-29 against `hashicorp/consul:2.0.4` and `2.1.0`:
  - A session with a time to live of 2 seconds was refused with a 500.
  - A `LockDelay` of `0s` was accepted. Within a lock delay, an acquire of the absent key an ended session had held
    answered `false`.
  - Destroying a session whose behavior is `delete` deleted its keys. Its renewal then answered 404, a key-value
    `acquire` with it 500, a transaction `lock` 409, and `check-session` on one of its keys 409.
  - A write without `acquire` over a held key kept the key's `Session` and showed a `LockIndex` of 0.
  - A `delete-cas` and a `set` of one key in one transaction gave the key a `CreateIndex` equal to the transaction's
    index, and a write transaction gave all its keys one `ModifyIndex`.
- **Observed** in a test run on 2026-12-22 against `hashicorp/consul:2.1.1`:
  - A transaction's `unlock` wrote the key's value and flags and cleared its `Session`, and an `unlock` and a `lock` of
    one key in one transaction moved it to another session.
  - A transaction's `lock` of a key another live session held failed with a 409 that named the `lock`, and a `delete`
    of a held key applied.
  - A session of 10 seconds that nobody renewed ended about 20 seconds after it was created.
  - A `LockDelay` of `61s` was accepted, so the provider checks the range itself.

## Decision

**A session is a Consul session with a time to live, no health checks and the delete behavior, which holds a marker key
in its keyspace. Everything bound to a session is a key it locks, which Consul deletes when the session ends. A grant
creates its key, and the key's `CreateIndex` is the grant's fencing token.**

1. **Opening.** The time to live is rounded up to whole seconds and to at least 10; above 86,400 seconds it fails as
   `limit-exceeded` (ADR-1013 rule 1). The provider creates the session with that time to live, `Behavior` `delete`,
   `NodeChecks` empty, the agent's node, and a `LockDelay` from the extension `consul.lock-delay` on `session.open`: a
   whole number of `ms` or `s` from 0 to 60 seconds, or `0s` by default. Every other operation refuses that extension
   as `unsupported`. It then locks the marker key `_a/<session id>/`, and destroys the session before it throws when
   that fails. The session id is the keyspace and Consul's id.
   - *No health check.* The agent the provider calls isn't the node the session stands for, and that agent's gossip
     health would end the sessions of healthy hosts. The time to live, which the host renews, keeps liveness.
   - *No lock delay by default.* Within one, locking a key the ended session held fails though the key is absent, so a
     lease would answer held with no holder and a member could not rejoin. The fencing token and the holder's deadline
     guard against a lost holder (ADR-1004, ADR-1018), and a host that wants the delay sets the extension.
2. **Renewing, closing and waiting.** Keep-alive renews and answers the time to live Consul names, which may be longer
   than the granted one under load; it answers ended on a 404, and for a session id that the provider never issued in
   the keyspace, or that isn't a GUID as Consul writes one, without a request. A renewal whose answer names no time to
   live the provider reads fails as `unavailable` with the outcome unknown, since Consul applied it. Close destroys,
   and is idempotent, and sends nothing for such an id. A wait reads the session's info in blocking reads until it is
   gone, and returns at once for such an id. Consul may end a session up to twice its time to live late and restarts
   the time on a leader failover, so the time to live is a lower bound and the holder's own deadline decides when it
   stops (ADR-1018).
3. **Binding.** Members, session-bound grants and session-bound records are keys the session locks, in a transaction
   that starts with `check-session` on its marker, whose failure is session ended (ADR-1040 rule 2). When the session
   ends, Consul deletes every key it holds, the marker included. A write that moves a key to another session, or to
   none, unlocks it from its old one in the same transaction, since a write without `acquire` keeps the lock.
4. **Grants.** A lease, semaphore slot or leadership creates its key, and the key of an expired or ended grant is
   deleted with `delete-cas` and created again in the same transaction. The fencing token is the key's `CreateIndex`,
   which the transaction's result returns and which grows with every write in the datacenter, so it exceeds every
   earlier grant of the resource even after a deletion. Renewals, and a leader's value, keep it. The owner token, 128
   random bits in base64url, sits in the grant's envelope, and renewal and release check it on a read before a write
   checked by index. A session-bound grant is locked by its session. One with a time to live holds a deadline
   (ADR-1041 rule 6), so leases, semaphores and elections declare `expiry.caller-clock`, and sessions and membership
   declare `expiry.server-clock`. The token is not `LockIndex`: that counts one key's acquisitions, restarts when the
   delete behavior deletes the key, showed 0 after a write without `acquire`, and needs a Consul session for each
   grant. This amends ADR-1013 rule 3.
5. **Leases.** The key `_l/<resource>/`. A consistent read that finds a live holder answers held, and the same session
   acquiring again gets its grant back. Wait-for-release reads the key in blocking reads until it is absent, or until
   its deadline passes on the waiter's clock.
6. **Semaphores.** `_m/<resource>/_capacity/` holds the capacity, and each slot is `_m/<resource>/_<index>/`. An acquire
   reads both in one consistent recursive read of `_m/<resource>/_`, which no key below the resource's starts with
   (ADR-1041 rule 1). Each attempt, and each read of a wait for a release, reads and parses up to 1,025 keys at the
   largest capacity, 1,024, in one answer that `MaxResponseBytes` must hold. A stored capacity that differs while a
   slot is live is a capacity conflict, a slot the session holds is returned, all slots live is full, and otherwise the
   lowest free slot is created in a transaction that checks the capacity key's index and writes the key again, so an
   acquire that changes the capacity fails when another created a slot since its read, and the other way round. Each
   slot's `CreateIndex` is its fencing token.
7. **Elections.** The key `_e/<role>/` holds the leader's value, up to 65,536 bytes, and the term is its `CreateIndex`.
   Resigning releases the grant as a lease's release does: after the owner check, one transaction checks the key's
   index and deletes it, since a `delete-cas` of a key already gone applies.
8. **Membership.** A member is `_g/<group>/_/<node id>/`, its node id written as a text segment (ADR-1041 rule 2),
   locked by its session, and holds the node id, address and metadata. Joining checks the marker and that the key is
   absent or the session's own, and a key another live session holds is node id taken. A view is one consistent
   recursive read of `_g/<group>/_/`, at its `X-Consul-Index`.
9. **Claims.** `_k/<name>/_<window start in Unix milliseconds>/` is created if absent, with the window's time to live as
   its deadline, in one transaction with its expiry entry (ADR-1013 rule 7,
   [ADR-1015](1015-occurrences-fail-closed-windows-align-to-the-epoch-and-notifications-number-each-topics-messages.md)
   rule 3). A live key is taken, and one past its deadline is replaced.
10. **The kit's timing.** State with a deadline on the caller's clock expires on the `TimeProvider` the conformance
    target hands the provider, which the target advances without waiting. Sessions expire on Consul's clock, after 10
    seconds at least and up to twice their time to live. The session story
    ([#82](https://github.com/NCodeGroup/Coordination/issues/82)) adds to the kit's target a `SessionTiming`: the
    shortest session time to live its server grants and the longest after an opening or a renewal that it may take to
    end one, 10 and 25 seconds for Consul. The tests of state that ends with a session use them instead of 2 seconds,
    and wait in real time: half the time to live to see the session alive, and the rest of the longest end to see it
    ended.

## Options considered

| Force | `CreateIndex` | `LockIndex` | A counter key per resource |
| --- | --- | --- | --- |
| F1 ends with its session | A session-locked key ends with it, and the key is the grant | A session must lock each grant's key | The grant's key is bound; the counter is not |
| F2 above every earlier grant | Grows with every write, so it exceeds earlier grants after a deletion | Restarts when the key is deleted, and shows 0 after a write without `acquire` | A counter that is never deleted grows |
| F3 a holder's conservative view | The holder's deadline and the token | The same | The same |
| F4 one round trip per grant | One transaction creates the key and returns the index | A session request, then a lock | A transaction that also writes the counter |
| F5 tests that finish | Caller-clock grants expire on the advanced clock | Needs a session per grant, 10 seconds at least | Same as `CreateIndex` |

- **`CreateIndex`.** Chosen: the grant's key creates it in the grant's own transaction, it exceeds every earlier grant's
  of the resource (F2), and a grant needs no session of its own (F4, F5). Its cost is that Consul's index, not a counter
  of the provider's, decides, which a restored snapshot can lower.
- **`LockIndex`.** Rejected (rule 4): it counts one key's acquisitions, restarts when the delete behavior deletes the
  key, showed 0 after a write without `acquire`, and needs a Consul session per grant.
- **A counter key per resource.** Rejected: it is one more key to write and contend on for every grant.
- **The `release` behavior, with unlocked keys read as absent.** Rejected: every read filters them, and a sweep must
  find what an ended session left.
- **A Consul session per grant, with a time to live.** Rejected for the reasons of ADR-1041: the shortest time to live
  is 10 seconds, an end may come up to twice late, and every grant would need a session request first.

## Consequences

- A session's end deletes what it binds, and watches see it
  ([ADR-1043](1043-consul-notifications-keep-a-topics-recent-messages-in-its-key-and-watches-diff-blocking-reads.md)).
- A session lives on the node of the agent the provider calls, so removing that node ends its sessions early, which
  fencing covers and the provider's readme says.
- Consul's 15-second lock delay is off unless a host asks for it.
- Tests of state that ends with a session take tens of seconds, since Consul's clock decides.
- You chose wrong if the `CreateIndex` of a later grant is lower than an earlier one's, such as after a restored
  snapshot. Then a record that supersedes this one weighs a counter key that never starts over.

## References

- [ADR-1004](1004-a-node-holds-a-session-that-binds-its-leases-and-membership-and-every-lease-grant-carries-a-fencing-token.md),
  [ADR-1008](1008-expiry-is-a-duration-on-the-providers-declared-clock-and-an-instant-becomes-one-at-the-caller-with-an-allowance-for-skew.md),
  [ADR-1012](1012-each-primitive-is-an-interface-whose-operations-are-named-with-the-guarantee-dimensions-they-carry.md),
  [ADR-1013](1013-ownership-is-granted-with-a-fencing-token-and-an-owner-token-and-bound-to-a-session-or-a-time-to-live.md),
  [ADR-1017](1017-the-conformance-kit-is-a-set-of-xunit-contract-classes-a-providers-tests-derive-from.md) and
  [ADR-1018](1018-a-holders-local-deadline-starts-before-its-request-and-ends-an-allowance-for-drift-before-the-time-to-live.md)
- [ADR-1028](1028-resp-ownership-state-lives-in-fixed-keys-per-keyspace-bound-to-sessions-through-one-index.md) and
  [ADR-1033](1033-postgresql-state-lives-in-tables-the-provider-migrates-shared-by-every-keyspace-with-each-keyspaces-revision-on-its-row.md),
  the RESP and PostgreSQL counterparts
- [ADR-1040](1040-the-consul-provider-runs-each-operation-as-one-request-one-transaction-or-a-bounded-loop-of-a-read-and-a-check-and-set.md),
  whose transactions check the marker,
  [ADR-1041](1041-consul-state-lives-in-kv-paths-of-escaped-segments-revised-by-consuls-index-and-expired-on-the-callers-clock.md),
  whose keys and deadlines these grants use, and
  [ADR-1043](1043-consul-notifications-keep-a-topics-recent-messages-in-its-key-and-watches-diff-blocking-reads.md),
  whose watches report a session's end
- Burrows, "The Chubby lock service for loosely-coupled distributed systems", OSDI 2006
- `src/NCode.Coordination.Testing/ProviderContractTests.cs`: the 2-second time to live and the clock advances of 1 and 2
  seconds
- [Consul: KV store HTTP API](https://developer.hashicorp.com/consul/api-docs/kv), read 2026-11-29: `cas`, `acquire`, a
  write without `acquire` over another session's lock, an entry's `LockIndex` and `Session`
- [Consul: Transactions HTTP API](https://developer.hashicorp.com/consul/api-docs/txn), read 2026-11-29: the verbs
  `lock`, `unlock`, `check-session`, `check-index`, `check-not-exists` and `delete-cas`, and the indexes a result
  gives for each written key
- [Consul: Session HTTP API](https://developer.hashicorp.com/consul/api-docs/session), read 2026-11-29: `LockDelay`,
  `Node`, `NodeChecks`, `Behavior`, the time to live's range, a session reaped up to twice its time to live late,
  the idempotent destroy, the info that answers `[]` and blocks, and the renewal's longer time to live
- [Consul: Sessions and distributed locks overview](https://developer.hashicorp.com/consul/docs/automate/session), read
  2026-11-29: what ends a session, the time to live as a lower bound that restarts on a leader failover, the `delete`
  behavior, the lock delay's range, and what a session without health checks keeps and gives up
- A test run on 2026-11-29 with `Invoke-WebRequest` against `hashicorp/consul:2.1.0` and `2.0.4`, one server each, on
  Docker Desktop for Windows: the 2-second time to live refused, the `0s` lock delay and the acquire answered `false`
  within one, a destroyed session's deleted keys and refusals, a write without `acquire` over a held key, and the
  `CreateIndex` of a `delete-cas` and `set` in one transaction
- A test run on 2026-12-22 with `Invoke-WebRequest` against `hashicorp/consul:2.1.1`, a development agent, in Docker:
  the value and flags an `unlock` writes, a `lock` over another session's key, a `delete` of a held key, when a session
  that nobody renews ends, and a `LockDelay` above 60 seconds
