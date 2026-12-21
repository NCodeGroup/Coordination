# 1050. etcd sessions are leases that end what they bind, and a grant's fencing token is its key's creation revision

- **Status:** Proposed
- **Date:** 2026-11-29
- **Deciders:** NCode Group

## Context

[ADR-1013](1013-ownership-is-granted-with-a-fencing-token-and-an-owner-token-and-bound-to-a-session-or-a-time-to-live.md)
gives sessions, membership, leases, semaphores, elections and claims their operations. A session's end ends everything
bound to it, and every grant carries a fencing token greater than every earlier grant of its resource. Its rule 3 names
the key's creation revision as etcd's fencing token. The etcd provider's operations are requests and transactions
([ADR-1048](1048-the-etcd-provider-runs-each-operation-as-one-request-or-a-bounded-loop-of-a-read-and-a-conditional-transaction.md)),
and its keys are escaped segments whose times to live are shared leases
([ADR-1049](1049-etcd-state-lives-in-keys-of-escaped-segments-revised-by-the-store-revision-and-expired-by-shared-leases.md)).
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
- **F4. One round trip per grant.** A grant is one transaction, never a lease request before each write.
- **F5. Tests that finish.** The conformance kit's expiry tests use times to live of 2 seconds, and wait 1 and then 2
  more seconds
  ([ADR-1017](1017-the-conformance-kit-is-a-set-of-xunit-contract-classes-a-providers-tests-derive-from.md),
  `src/NCode.Coordination.Testing/ProviderContractTests.cs`). The RESP and PostgreSQL targets wait in real time.

What etcd offers (read 2026-11-29; sources under References):

- **Leases.** A lease is granted with a time to live in seconds, which the server may raise, and a key put with the
  lease is deleted when the lease ends. A lease is kept alive by a request that resets its time to live, and revoked by
  another. The reference reports a lease's remaining and granted time to live. Every key attached to a lease is deleted
  at one revision, which a watch sees.
- **Keys and transactions.** A key carries its creation revision, its modification revision and a version that counts
  its writes since its creation. A transaction compares a key's `VERSION`, `CREATE`, `MOD`, `VALUE` or `LEASE`, and a
  compare of `CREATE` 0 holds for an absent key. Every write raises one store-wide revision.
- **Guarantees.** A lease expires by its wall-clock time to live. A client that times out may not know whether its
  operation completed, and etcd may abort operations at a leader election without answering them.
- **Observed** in a test run on 2026-11-29 against `v3.7.4`, `v3.6.17` and `v3.5.36`, and a cluster of three `v3.7.4`
  members:
  - A lease asked for 0 or 1 second was granted 2. A lease of 9,000,000,001 seconds got 400 with `code` 11.
  - A key of a 2-second lease was gone 2.1 to 2.6 seconds after the grant, in five runs on `3.7.4` and five on
    `3.5.36`.
  - A keep-alive answered one result and ended its stream. A keep-alive of an expired lease answered 200 without `TTL`,
    its revoke 404 with `code` 5, and a put or a transaction naming it 404 with `code` 5, a transaction only when the
    branch it chose held that put.
  - A key deleted and put again took another `create_revision` and `version` 1, and a put to a present key kept its
    `create_revision`.
  - A lease's expiry arrived on a watch as a DELETE at its revision.
  - In the cluster, a 10-second lease with 3 seconds left showed 6 seconds left 4 seconds after its leader stopped.

## Decision

**A session is an etcd lease that holds a marker key in its keyspace. Everything bound to a session is a key attached to
its lease, which etcd deletes when the lease ends. A grant creates its key, and the key's creation revision is the
grant's fencing token.**

1. **Opening.** The time to live is rounded up to whole seconds; etcd grants at least 2, and the granted TTL is
   returned, never shorter than asked (ADR-1013 rule 1). One above etcd's maximum fails as `limit-exceeded`
   ([ADR-1047](1047-the-etcd-provider-speaks-etcds-json-gateway-through-requests-of-its-own-and-can-share-the-hosts-httpclient.md)
   rule 5). The provider grants the lease, then creates the marker `_a/<lease id as 16 lowercase hex digits>/` with it
   in a `Txn` comparing `CREATE` 0, and revokes the lease before throwing when that fails. The session id is the
   keyspace and the lease id.
2. **Renewing, closing and waiting.** A keep-alive sends one `/v3/lease/keepalive`: an answer with a `TTL` is renewed
   with it, and one without is ended. Close revokes, and a 404 means the lease had ended, so close is idempotent. A wait
   reads the marker at once and then every 100 ms until it is absent, so it ends up to 100 ms after etcd deleted the
   marker; once the watches of
   [ADR-1051](1051-etcd-notifications-are-numbered-by-their-topic-keys-version-and-watches-resume-from-the-last-revision-delivered.md)
   are built, it watches the marker until its deletion instead (ADR-1051 rule 8). etcd may hold a lease longer than its
   TTL, as after a change of leader, so the TTL is a lower bound and the holder's own deadline decides when it stops
   (ADR-1018).
3. **Binding.** Members, session-bound grants and session-bound records are keys put with the session's lease, in a
   `Txn` comparing the marker's `VERSION` above 0, whose failure is session ended (ADR-1048 rule 2). When the lease
   ends, etcd deletes every key attached to it, the marker included, at one revision. A write that moves a key to
   another lifetime puts it with that lifetime's lease, or with none.
4. **Grants.** A lease, semaphore slot or leadership creates its key with a `Txn` comparing `CREATE` 0. The fencing
   token is the key's `create_revision`, which grows with every write in the store, so it exceeds every earlier grant of
   the resource even after a deletion; renewals keep it, since a put to a present key keeps its creation revision. The
   owner token, 128 random bits in base64url, sits in the grant's envelope. Renewal and release read the key, check the
   owner token and the creation revision, and send a `Txn` comparing the `MOD` they read (ADR-1048 rule 4). A grant with
   a time to live takes a pooled lease (ADR-1049 rule 6), and a renewal moves it to another, so leases, semaphores and
   elections declare `expiry.server-clock`.
5. **Leases.** The key `_l/<resource>/`. The failure branch of an acquire ranges the key and the marker: another holder
   is held, the same session's grant is returned, and a missing marker is session ended. Wait-for-release reads the key
   at once and then every 100 ms until it is absent; once ADR-1051's watches are built, it watches the key from the
   revision read until its deletion instead (ADR-1051 rule 2).
6. **Semaphores.** Each slot is `<semaphore key>_<index>/`, holding the capacity in its envelope. An acquire reads the
   slots in one range: a live slot of another capacity is a capacity conflict, a slot the session holds is returned, all
   slots live is full, and otherwise it creates the lowest free slot in a `Txn` comparing `MOD` below the read's
   revision plus one over the slots' range (ADR-1048 rules 4 and 9). Each slot's creation revision is its fencing
   token.
7. **Elections.** The key `_e/<role>/` holds the leader's value, up to 65,536 bytes, and the term is its creation
   revision. Resigning deletes the key with a `Txn` comparing that revision after the owner check.
8. **Membership.** A member is `_g/<group>/_<node id>/`, attached to its session's lease, and holds the node id,
   address and metadata. A join reads the group's members: a member key another session's lease holds is node id
   taken, and otherwise a `Txn` compares the marker, the member's `MOD`, or `CREATE` 0, and the `MOD` of each other key
   of the session's lease in the group, deletes those keys, since a session that joins again replaces its entry, and
   puts the member. A view is one linearizable range of the group at its revision.
9. **Claims.** `_k/<name>/_<window start in Unix milliseconds>/` is created with a `Txn` comparing `CREATE` 0, with a
   pooled lease of the window's time to live (ADR-1013 rule 7,
   [ADR-1015](1015-occurrences-fail-closed-windows-align-to-the-epoch-and-notifications-number-each-topics-messages.md)
   rule 3). A present key is taken, since etcd deletes it when it expires.
10. **The kit's timing.** The conformance target waits in real time, as the RESP and PostgreSQL targets do. A 2-second
    time to live takes a 2-second lease of its own (ADR-1049 rule 6), whose key etcd deleted 2.1 to 2.6 seconds after
    the grant, inside the kit's 3 seconds.

## Options considered

| Force | The key's creation revision | The key's version | A counter key per resource |
| --- | --- | --- | --- |
| F1 ends with its session | A key attached to the session's lease ends with it, and the key is the grant | Same | The grant's key is bound; the counter is not |
| F2 above every earlier grant | Grows with every write, so it exceeds earlier grants after a deletion | Starts at 1 again when the key is created again | A counter that is never deleted grows |
| F3 a holder's conservative view | The holder's deadline and the token | The same | The same |
| F4 one round trip per grant | One `Txn` creates the key, and a read gives the revision | Same | A `Txn` that also writes the counter |
| F5 tests that finish | A 2-second lease ends in about 2.6 seconds | Same | Same |

- **The key's creation revision.** Chosen: the grant's key creates it in the grant's own `Txn`, it exceeds every earlier
  grant's of the resource even after a deletion (F2), and a grant needs no lease of its own beyond its time to live
  (F4). Its cost is that etcd's revision, not a counter of the provider's, decides, which a restored snapshot can lower.
- **The key's version.** Rejected: it starts at 1 again when the key is created again, so a later grant could carry a
  lower token than an earlier one.
- **A counter key per resource.** Rejected: it is one more key to write and contend on for every grant.
- **Keys with deadlines and no leases.** Rejected for the reasons of ADR-1049: etcd would not end a session's keys at
  one revision, and a sweep would have to find what an ended session left.
- **A lease per grant, kept alive by the holder.** Rejected: it is one more keep-alive per grant, when the session
  already proves the holder alive.

## Consequences

- A lease's end deletes what it binds, and watches see it at its revision.
- A leader change may lengthen a session, which fencing covers.
- Session and expiry tests take seconds, since etcd's clock decides.
- You chose wrong if a creation revision falls for a later grant, such as after a restored snapshot. Then a record that
  supersedes this one keeps a counter that never starts over.

## References

- [ADR-1004](1004-a-node-holds-a-session-that-binds-its-leases-and-membership-and-every-lease-grant-carries-a-fencing-token.md),
  [ADR-1008](1008-expiry-is-a-duration-on-the-providers-declared-clock-and-an-instant-becomes-one-at-the-caller-with-an-allowance-for-skew.md),
  [ADR-1012](1012-each-primitive-is-an-interface-whose-operations-are-named-with-the-guarantee-dimensions-they-carry.md),
  [ADR-1013](1013-ownership-is-granted-with-a-fencing-token-and-an-owner-token-and-bound-to-a-session-or-a-time-to-live.md),
  [ADR-1017](1017-the-conformance-kit-is-a-set-of-xunit-contract-classes-a-providers-tests-derive-from.md) and
  [ADR-1018](1018-a-holders-local-deadline-starts-before-its-request-and-ends-an-allowance-for-drift-before-the-time-to-live.md)
- [ADR-1028](1028-resp-ownership-state-lives-in-fixed-keys-per-keyspace-bound-to-sessions-through-one-index.md),
  [ADR-1033](1033-postgresql-state-lives-in-tables-the-provider-migrates-shared-by-every-keyspace-with-each-keyspaces-revision-on-its-row.md)
  and
  [ADR-1042](1042-consul-sessions-delete-what-they-hold-when-they-end-and-a-grants-fencing-token-is-its-keys-creation-index.md),
  the RESP, PostgreSQL and Consul counterparts
- [ADR-1048](1048-the-etcd-provider-runs-each-operation-as-one-request-or-a-bounded-loop-of-a-read-and-a-conditional-transaction.md),
  whose transactions check the marker,
  [ADR-1049](1049-etcd-state-lives-in-keys-of-escaped-segments-revised-by-the-store-revision-and-expired-by-shared-leases.md),
  whose keys and leases these grants use, and
  [ADR-1051](1051-etcd-notifications-are-numbered-by-their-topic-keys-version-and-watches-resume-from-the-last-revision-delivered.md),
  whose watches report a session's end
- Burrows, "The Chubby lock service for loosely-coupled distributed systems", OSDI 2006
- `src/NCode.Coordination.Testing/ProviderContractTests.cs`: the 2-second time to live and the waits of 1 and 2 seconds
- [etcd: API reference](https://etcd.io/docs/v3.7/dev-guide/api_reference_v3/), read 2026-11-29: the lease service's
  grant, keep-alive, revoke and time-to-live messages, a put's `lease`, and the compares' targets `VERSION`, `CREATE`,
  `MOD`, `VALUE` and `LEASE`
- [etcd: etcd API](https://etcd.io/docs/v3.7/learning/api/), read 2026-11-29: a key's creation and modification
  revisions and version, a transaction's If, Then and Else, and leases granted with a server-selected time to live and
  kept alive
- [etcd: KV API guarantees](https://etcd.io/docs/v3.7/learning/api_guarantees/), read 2026-11-29: a lease's expiry by its
  wall-clock time to live, an operation whose completion a timed-out client cannot know, and operations aborted at a
  leader election
- A test run on 2026-11-29 with `Invoke-WebRequest` and `HttpClient` against `quay.io/coreos/etcd` `v3.7.4`, `v3.6.17`
  and `v3.5.36`, one member each, and a cluster of three `v3.7.4` members, on Docker Desktop for Windows, Linux engine
  29.8.2: the lease granted at 2 seconds for 0 and 1, the refused 9,000,000,001, a 2-second lease's key gone 2.1 to
  2.6 seconds after the grant, the keep-alive's one result, a lease expired for a keep-alive, a revoke, a put and a
  transaction, the creation revision of a key put again, the expiry as a DELETE, and the lease's time left after its
  leader stopped
