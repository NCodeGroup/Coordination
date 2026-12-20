# 1049. etcd state lives in keys of escaped segments, revised by the store's revision and expired by shared leases

- **Status:** Proposed
- **Date:** 2026-11-29
- **Deciders:** NCode Group

## Context

The etcd provider runs each operation as one request, or a bounded loop of a read and a conditional transaction
([ADR-1048](1048-the-etcd-provider-runs-each-operation-as-one-request-or-a-bounded-loop-of-a-read-and-a-conditional-transaction.md)).
It has to decide where its state lives in etcd's key space, how a key becomes an etcd key, where a revision comes from,
and how a time to live is kept:

- **A keyspace and a key.** A keyspace is a cluster name and up to 8 typed segments, and a key is up to 16 segments of
  text (up to 256 UTF-16 code units), numbers or UUIDs (`src/NCode.Coordination.Abstractions/Keys/`). A continuation
  token is at most 1,024 characters (`CoordinationLimits.MaxContinuationTokenLength`).
- **A listing and a revision.** A listing includes the prefix's own record, and a revision is greater for every later
  write in its keyspace
  ([ADR-1014](1014-records-carry-a-keyspace-wide-revision-and-watches-and-transactions-are-written-in-it.md) rules 1
  and 3).
- **Expiry.** A provider whose server can expire a key measures on the server's clock
  ([ADR-1008](1008-expiry-is-a-duration-on-the-providers-declared-clock-and-an-instant-becomes-one-at-the-caller-with-an-allowance-for-skew.md)
  rule 2).

The forces:

- **F1. A prefix lists as one range.** A listing, a watch and a membership view read a prefix, a page at a time.
- **F2. No two keys share a key.** Two different typed keys never meet at one etcd key, and an etcd key is never read as
  another key's.
- **F3. Every write raises a revision.** A record's revision is greater for every later write in its keyspace
  (ADR-1014 rule 1).
- **F4. Expiry never shorter than asked, and the kit's 2 seconds kept.** State lives at least as long as its duration
  says (ADR-1008 rule 3), and the conformance kit's expiry tests use times to live of 2 seconds.
- **F5. Cost per write.** Each write is a replicated write, and each extra request is a round trip.
- **F6. Leases etcd keeps.** Each lease is state the cluster holds in memory and replicates until it ends, so the number
  of leases is a load on the cluster.
- **F7. Readable keys.** An operator who lists the store finds each key's keyspace, primitive and segments.

What etcd offers (read 2026-11-29; sources under References):

- **Keys and revisions.** A key and a value are bytes. A range reads one key, or every key from a key up to a range end,
  which for a prefix is the prefix with its last byte raised by one, in key order. Every write raises one store-wide
  revision, and a key carries its creation revision, its modification revision and a version that counts its writes
  since its creation. A response's header names the revision it read at.
- **Leases.** A lease is granted with a time to live in seconds, which the server may raise to a floor, and a key put
  with a lease is deleted when the lease ends. A put names the key's lease, or `ignore_lease` to keep the one the key
  has. A lease's expiry is measured on the server by its wall-clock time to live, and a key's
  deletion by expiry arrives at a revision that a watch sees. The reference reports a lease's remaining and granted
  time to live.
- **Observed** in a test run on 2026-11-29 against `v3.7.4`, `v3.6.17` and `v3.5.36`, and a cluster of three `v3.7.4`
  members:
  - A lease asked for 0 or 1 second was granted 2. A lease of 9,000,000,001 seconds got 400 with `code` 11.
  - A key of a 2-second lease was gone 2.1 to 2.6 seconds after the grant, in five runs on `3.7.4` and five on
    `3.5.36`.
  - A keep-alive of an expired lease answered 200 without `TTL`, its time-to-live request answered `TTL` -1, its revoke
    404 with `code` 5, and a put or a transaction naming it 404 with `code` 5, a transaction only when the branch it
    chose held that put.
  - A key deleted and put again took another `create_revision` and `version` 1, and a put to a present key kept its
    `create_revision`.
  - A watch from a past revision replayed every event after it, each with its `mod_revision`, and a lease's expiry
    arrived as a DELETE at its revision. A range at a compacted revision got 400 with `code` 11.
  - In the cluster, a 10-second lease with 3 seconds left showed 6 seconds left 4 seconds after its leader stopped.

## Decision

**A key is an etcd key of the provider's prefix, the keyspace, a primitive's tag and the key's segments, each escaped so
it never holds a `/`, so a prefix lists as one range. A record's revision is its key's modification revision. Every time
to live is an etcd lease measured on etcd's clock, shared by writes whose deadlines fall within a reuse window.**

1. **Keys.** `<prefix><cluster>/<keyspace segment>/…/_<tag>/<key segment>/…/`, then `p<depth>/` for a key whose
   partition depth is above 0, every part ending in `/`: two keys that differ only in their depth are different keys,
   and the depth comes last, so a key still lists under each of its prefixes. The prefix is `ncode-coordination/` by
   default and set in the options: 1 to 128 characters of letters, digits, `-`, `_`, `.` and `/`, ending in `/`. Tags:
   `_r` records, `_o` occurrences, `_c` counters, `_q` sequences, `_s` sets, `_l` leases, `_m` semaphores, `_e`
   elections, `_k` claims, `_g` membership groups, `_n` notification topics and `_a` sessions, as
   [ADR-1041](1041-consul-state-lives-in-kv-paths-of-escaped-segments-revised-by-consuls-index-and-expired-on-the-callers-clock.md)
   rule 1's, without its `_x`, since etcd's leases need no expiry index. A primitive keeps its own keys under `<key>_`,
   such as a semaphore's slots, and reads them through that prefix only, never through a range of the key's own path.
2. **Segments.** As ADR-1041 rule 2: a kind letter, then the value. Text is `t` and its UTF-8 bytes, where `A`–`Z`,
   `a`–`z`, `0`–`9`, `-`, `.` and `_` stand for themselves and every other byte is `~` and two uppercase hex digits; a
   number is `n` and its invariant decimal; a UUID is `u` and its 32 lowercase hex digits. Text whose escaped form
   exceeds 64 characters is `h` and the base64url SHA-256 digest of its UTF-8 bytes, without padding. A segment is at
   most 66 bytes with its `/`, so a key stays under 2,048 bytes. Every value carries its key's typed segments, so a
   listing and a watch read a digested key from the value.
3. **Values.** A versioned envelope of the provider's own: the key's segments and the record's bytes, or the
   primitive's state, such as a count, a grant, a member or a topic's message. A record's envelope is binary: the
   version byte 1, the count of the key's segments, each segment as its kind letter and its value, then the record's
   bytes. It holds nothing else, so the same key and bytes always give the same envelope, which a value-equals
   condition compares with the stored value (ADR-1048 rule 8), and a key's lease, not its value, gives its lifetime.
   JSON would carry the bytes in base64, a third longer against the request limit of ADR-1048 rules 3 and 6.
4. **Revisions.** A record's revision is its key's `mod_revision`, a listing's the range's header `revision`: etcd's
   store-wide revision, which grows with every write and need not be consecutive, as ADR-1014 rule 1 allows. Restoring a
   snapshot is outside every profile's declarations, since a revision read before it can name another write after it.
5. **Listing.** Each page is one linearizable range from after the token to the end of the prefix's name at partition
   depth 0, since a prefix's depth doesn't narrow a listing, in etcd's key order, so the prefix's own record at depth 0
   comes first. Its `limit` is the page size, or fewer: as many records as fit in `MaxResponseBytes`, less 1,024 bytes
   for the answer's header, at the most a listed record takes, 107,076 bytes for its key of up to 2,048 bytes and its
   envelope of up to 77,874 bytes, both sent in base64, and 512 bytes of other fields, and at least 1, so 156 at the
   default 16 MiB. A page may so hold fewer records than its limit and still carry a continuation token, as ADR-1014
   rule 3 allows. The continuation token is the last key's text from the listing prefix's closing `/` on, so the
   prefix's own record gives `/`: at most 15 segments of 66 bytes, that `/` and a depth's `p16/`, 995 characters. The
   page's revision is the range's, and a listed record's key is its envelope's segments at the partition depth that its
   etcd key's last part, `p<depth>/`, names, or 0 when its last part is a segment.
6. **Leases for times to live.** A time to live is rounded up to whole seconds, and to etcd's 2-second floor. Each
   provider instance pools the leases it grants, each with its granted TTL and the instant, on the instance's monotonic
   clock, before it sent the grant. A write with time to live `t` attaches its key to a pooled lease whose remaining
   time, the granted TTL less the time since that instant, is at least `t` and at most `t + w`; `w`, the reuse window,
   is an eighth of `t` rounded down to whole seconds, at most 60 seconds. When none fits, the write first grants a lease
   of `t + w` seconds and pools it. A key lives at least `t` on etcd's clock, which starts after the instant, and at
   most `w` and etcd's expiry delay longer; below 8 seconds each write takes a lease of its own, the kit's 2 seconds
   among them. Pooled leases are never kept alive or revoked; etcd ends them. A 404 for a pooled lease drops it from the
   pool, and the operation sends once more with another.
7. **The server's clock.** Every primitive declares `expiry.server-clock`. etcd may hold a lease longer than its TTL, as
   after a change of leader, never shorter, and
   [ADR-1018](1018-a-holders-local-deadline-starts-before-its-request-and-ends-an-allowance-for-drift-before-the-time-to-live.md)'s
   holder deadline covers the rest.
8. **What each lifetime takes.** A persistent key has no lease. A key with a time to live takes a pooled lease, and a
   write that slides it takes one for the time to live it sets (ADR-1008 rule 7). A counter's time to live applies when
   the increment creates it; later increments put with `ignore_lease`
   ([ADR-1015](1015-occurrences-fail-closed-windows-align-to-the-epoch-and-notifications-number-each-topics-messages.md)
   rule 4). A session-bound key takes its session's lease
   ([ADR-1050](1050-etcd-sessions-are-leases-that-end-what-they-bind-and-a-grants-fencing-token-is-its-keys-creation-revision.md)).

## Options considered

| Force | Leases shared within a reuse window | A lease per key | Leases shared by fixed buckets | A deadline on the caller's clock with a sweep |
| --- | --- | --- | --- | --- |
| F1 prefix in one range | Keys under one prefix, whatever the lifetime | Same | Same | Same |
| F2 no shared key | Escaped segments, kind letters | Same | Same | Same |
| F3 revision per write | `mod_revision`, raised by every write | Same | Same | Same |
| F4 no shorter than asked, at 2 seconds | A key lives at least its time to live, and a lease of its own below 8 seconds | Exactly the time to live, from the grant | A key lives up to a bucket longer | A deadline to the millisecond |
| F5 cost per write | One request, plus a grant when no pooled lease fits | A grant before each write | One grant per bucket | One write, plus a sweep's |
| F6 leases etcd keeps | A few per distinct time to live | One per write | One per bucket | None |
| F7 readable keys | Kind letters and escaped text, a digest only past 64 escaped characters | Same | Same | Same |

- **Leases shared within a reuse window.** Chosen: etcd measures the expiry and deletes the key at a revision a watch
  sees, a key never lives shorter than asked, the kit's 2-second times to live get a lease each, and a busy instance
  grants a few leases instead of one per write. Its cost is a key that may outlive its time to live by an eighth of it,
  at most a minute, which ADR-1008 rule 3's rounding up allows.
- **A lease per key.** Rejected: it needs a second request and a lease for every write, so the hottest paths,
  occurrences and claims, double their round trips, and etcd keeps a lease per key.
- **Leases shared by fixed buckets.** Rejected: a key would live until its bucket's lease ends, so a 2-second time to
  live could live up to a bucket longer, which the kit's expiry tests refuse.
- **A deadline on the caller's clock with a sweep.** Rejected: etcd measures expiry itself, so ADR-1008 rule 2 asks for
  its clock, and a sweep only adds load and a second source of truth.
- **Raw bytes with length prefixes for segments.** Rejected: the keys would be unreadable to an operator (F7).
- **No digest for long text.** Rejected: a continuation token of a deep key could exceed 1,024 characters.

## Consequences

- An occurrence or a claim is one `Txn`, plus a grant when no pooled lease fits.
- A key may outlive its time to live by an eighth of it, at most a minute, which ADR-1008 rule 3's rounding up allows.
- A busy instance holds a few leases per distinct time to live.
- etcd deletes an expired key at a revision that a watch sees, so a watch reports an expiry as a deletion
  ([ADR-1051](1051-etcd-notifications-are-numbered-by-their-topic-keys-version-and-watches-resume-from-the-last-revision-delivered.md)).
- Tests that exercise expiry wait for etcd's clock, with the kit's 2-second times to live.
- You chose wrong if leases load etcd at a consumer's scale. Then a record that replaces this one weighs wider windows,
  or leases shared across instances.

## References

- [ADR-1008](1008-expiry-is-a-duration-on-the-providers-declared-clock-and-an-instant-becomes-one-at-the-caller-with-an-allowance-for-skew.md),
  [ADR-1012](1012-each-primitive-is-an-interface-whose-operations-are-named-with-the-guarantee-dimensions-they-carry.md),
  [ADR-1014](1014-records-carry-a-keyspace-wide-revision-and-watches-and-transactions-are-written-in-it.md),
  [ADR-1015](1015-occurrences-fail-closed-windows-align-to-the-epoch-and-notifications-number-each-topics-messages.md),
  [ADR-1018](1018-a-holders-local-deadline-starts-before-its-request-and-ends-an-allowance-for-drift-before-the-time-to-live.md),
  [ADR-1024](1024-the-resp-provider-keeps-each-keyspace-in-one-cluster-slot-with-its-revision-beside-it.md),
  [ADR-1027](1027-resp-records-live-in-one-table-per-keyspace-indexed-by-digests-of-their-segments.md),
  [ADR-1033](1033-postgresql-state-lives-in-tables-the-provider-migrates-shared-by-every-keyspace-with-each-keyspaces-revision-on-its-row.md)
  and
  [ADR-1041](1041-consul-state-lives-in-kv-paths-of-escaped-segments-revised-by-consuls-index-and-expired-on-the-callers-clock.md),
  the contracts and the RESP, PostgreSQL and Consul counterparts
- [ADR-1048](1048-the-etcd-provider-runs-each-operation-as-one-request-or-a-bounded-loop-of-a-read-and-a-conditional-transaction.md),
  whose transactions write these keys,
  [ADR-1050](1050-etcd-sessions-are-leases-that-end-what-they-bind-and-a-grants-fencing-token-is-its-keys-creation-revision.md),
  whose sessions are leases, and
  [ADR-1051](1051-etcd-notifications-are-numbered-by-their-topic-keys-version-and-watches-resume-from-the-last-revision-delivered.md),
  whose watches read these revisions
- `src/NCode.Coordination.Abstractions/Keys/`: the keyspace's and the key's limits
- [etcd: API reference](https://etcd.io/docs/v3.7/dev-guide/api_reference_v3/), read 2026-11-29: the range, put and
  delete messages, `range_end`, `limit`, `ignore_lease`, the lease's granted and remaining time to live, and the
  header's `revision`
- [etcd: etcd API](https://etcd.io/docs/v3.7/learning/api/), read 2026-11-29: revisions, a key's creation and
  modification revisions and version, and leases granted with a server-selected time to live
- [etcd: KV API guarantees](https://etcd.io/docs/v3.7/learning/api_guarantees/), read 2026-11-29: linearizable reads, a
  lease's expiry by its wall-clock time to live, and watch events ordered by revision
- A test run on 2026-11-29 with `Invoke-WebRequest` and `HttpClient` against `quay.io/coreos/etcd` `v3.7.4`, `v3.6.17`
  and `v3.5.36`, one member each, and a cluster of three `v3.7.4` members, on Docker Desktop for Windows, Linux engine
  29.8.2: the lease granted at 2 seconds for 0 and 1, the refused 9,000,000,001, a 2-second lease's key gone 2.1 to
  2.6 seconds after the grant, a lease expired for a keep-alive, a time-to-live request, a revoke, a put and a
  transaction, the creation revision of a key put again, the replayed watch and the expiry as a DELETE, the compacted
  range, and the lease's time left after its leader stopped
