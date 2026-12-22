# 1041. Consul state lives in KV paths of escaped segments, revised by Consul's index and expired on the caller's clock

- **Status:** Proposed
- **Date:** 2026-11-29
- **Deciders:** NCode Group

## Context

The Consul provider runs each operation as one request, one transaction or a bounded loop of a read and a check-and-set
([ADR-1040](1040-the-consul-provider-runs-each-operation-as-one-request-one-transaction-or-a-bounded-loop-of-a-read-and-a-check-and-set.md)).
It has to decide where its state lives in Consul's key-value store, how a key becomes a path, where a revision comes
from, and how a time to live is kept:

- **A keyspace and a key.** A keyspace is a cluster name and up to 8 typed segments, and a key is up to 16 segments of
  text (up to 256 UTF-16 code units), numbers or UUIDs (`src/NCode.Coordination.Abstractions/Keys/`).
- **A listing and a revision.** A listing includes the prefix's own record, and a revision is greater for every later
  write in its keyspace
  ([ADR-1014](1014-records-carry-a-keyspace-wide-revision-and-watches-and-transactions-are-written-in-it.md) rules 1
  and 3).
- **Expiry.** A provider whose server can't expire a key measures on the caller's clock
  ([ADR-1008](1008-expiry-is-a-duration-on-the-providers-declared-clock-and-an-instant-becomes-one-at-the-caller-with-an-allowance-for-skew.md)
  rule 2,
  [ADR-1015](1015-occurrences-fail-closed-windows-align-to-the-epoch-and-notifications-number-each-topics-messages.md)
  rule 1).

The forces:

- **F1. A prefix lists in one read.** A listing, a watch and a membership view read a prefix, a page at a time.
- **F2. No two keys share a path.** Two different typed keys never meet at one path, and a path is never read as
  another key's.
- **F3. Every write raises a revision.** A record's revision is greater for every later write in its keyspace
  (ADR-1014 rule 1).
- **F4. Expiry no shorter than asked, at the kit's 2 seconds.** State lives at least as long as its duration says
  (ADR-1008 rule 3), and the conformance kit's expiry tests use times to live of 2 seconds.
- **F5. Cost per write.** Each write is a Raft write, and each extra request is a round trip.
- **F6. Bounded storage.** Expired state is reclaimed, and no key grows without a limit.
- **F7. Readable paths.** An operator who lists the store finds each key's keyspace, primitive and segments.

What Consul offers (read 2026-11-29; sources under References):

- **Keys and values.** A value is at most 512 KB, and a read of an absent key answers 404. A read with `recurse`
  answers every key under a prefix, `keys` lists only names, and `separator` groups names at a delimiter. A recursive
  read answers `X-Consul-Index`, the latest `ModifyIndex` in the prefix.
- **An entry** carries `CreateIndex`, `ModifyIndex`, `LockIndex`, `Flags`, `Session` and `Value`. `Flags` is a 64-bit
  number that the client owns and Consul never reads.
- **Writes.** `cas=0` writes only an absent key, and `cas=N` only a key whose `ModifyIndex` is N.
- **Sessions.** A session's time to live is 10 to 86,400 seconds. It is a lower bound: Consul may end a session up to
  twice its time to live late, and restarts the time on a leader failover. It advises few sessions, and a session's
  `Behavior` of `delete` deletes the keys it holds.
- **Blocking reads.** A read with `index` and `wait` returns when the index passes the one given or the wait ends, with
  no guarantee of a change. An index that goes backwards, after a restored snapshot, the removal of a list's highest
  key or an upgrade, has to be reset.
- **Observed** in a test run on 2026-11-29 against `hashicorp/consul:2.0.4` and `2.1.0`:
  - A `%2F` in a request path was stored as `/`.
  - A key ending in `/` behaved as any other key, and `2.0.4` took a key of 60,000 characters.
  - A session with a time to live of 2 seconds was refused with a 500.
  - A recursive read's index rose when the prefix's highest key was deleted, and ignored writes elsewhere.

## Decision

**A key is a KV path of the provider's prefix, the keyspace, a primitive's tag and the key's segments, each escaped so
it never holds a `/`, so a prefix lists as one recursive read. A record's revision is its key's `ModifyIndex`. Every
time to live but a session's is a deadline on the caller's clock in the key's `Flags`, honored by every read at once and
removed by a sweep.**

1. **Paths.** `<prefix><cluster>/<keyspace segment>/…/_<tag>/<key segment>/…/`, every part ending in `/`, which Consul
   treats as any other key. The prefix is `ncode-coordination/` by default and set in the options: 1 to 128 characters
   of letters, digits, `-`, `_`, `.` and `/`, ending in `/` and not starting with one. Tags: `_r` records, `_o`
   occurrences, `_c` counters, `_q` sequences, `_s` sets, `_l` leases, `_m` semaphores, `_e` elections, `_k` claims,
   `_g` membership groups, `_n` notification topics, `_a` sessions and `_x` the expiry index. A primitive names the keys
   it keeps under a key `_<name>/`, such as a semaphore's slots; no segment starts with `_`, so they never meet a key's
   segments. A key's path is also the start of every path below it, such as key `a/b`'s below key `a`'s, so a primitive
   reads, lists and deletes the keys it keeps through the prefix `<key path>_`, which only they start with, and never
   through a recursive read or delete of the key's own path.
2. **Segments.** A kind letter, then the value: text is `t` and its UTF-8 bytes, where `A`–`Z`, `a`–`z`, `0`–`9`, `-`,
   `.` and `_` stand for themselves and every other byte is `~` and two uppercase hex digits; a number is `n` and its
   invariant decimal; a UUID is `u` and its 32 lowercase hex digits. Text whose escaped form exceeds 64 characters is
   `h` and the base64url SHA-256 digest of its UTF-8 bytes, without padding. No segment holds `/` or `%`, since Consul
   decodes `%2F` into `/` in a request path, and none is `.` or `..`. A path stays under 2,048 bytes. Every value
   carries its key's typed segments, so a listing and a watch read the key from the value, never from a digest.
3. **Values.** A versioned envelope of the provider's own: the key's segments, the lifetime (persistent, a time to live
   or a session) and the record's bytes, or the primitive's state, such as a count, a grant, a member or a topic; well
   under Consul's 512 KB for a record of 65,536 bytes.
4. **Revisions.** A record's revision is its key's `ModifyIndex`, the Raft index of the write that last changed it,
   which grows with every write in the datacenter. A listing's or a watch's revision is the recursive read's
   `X-Consul-Index`, which a deletion under the prefix raises too. An index that goes backwards, after a restored
   snapshot, a reaped deletion or an upgrade, makes a watch resync
   ([ADR-1043](1043-consul-notifications-keep-a-topics-recent-messages-in-its-key-and-watches-diff-blocking-reads.md)).
   Restoring a snapshot is outside every profile's declarations, since a revision read before it can name another write
   after it.
5. **Listing.** Each page is one consistent recursive read of the prefix; its live records are ordered by the SHA-256
   digest of their paths, and a page holds up to its limit after the token. The continuation token is the base64url
   digest of the page's last path, 43 characters, and the page's revision is the read's `X-Consul-Index`, raised to the
   greatest `ModifyIndex` the read found and to at least 1, so a page never reports a revision below a record it lists,
   and an index of 0, which Consul reports for none, counts as 1, as Consul's guidance on blocking queries asks.
6. **Expiry on the caller's clock.** A key with a time to live holds its deadline in `Flags`: the Unix milliseconds of
   the `TimeProvider` the host registers, read once before the request is sent, plus the time to live rounded up to the
   millisecond. Every read treats a key past its deadline on the reader's clock as absent, and a write replaces it with
   a `delete-cas` in its transaction. The provider declares `expiry.caller-clock` for the primitives whose state takes a
   time to live, records, occurrences, sets, counters, leases, semaphores, elections and claims, and
   `expiry.server-clock` for sessions and membership, whose expiry Consul measures
   ([ADR-1042](1042-consul-sessions-delete-what-they-hold-when-they-end-and-a-grants-fencing-token-is-its-keys-creation-index.md));
   sequences, record watches and notifications have no expiry and declare none. The contracts still take a duration
   (ADR-1008 rule 1); the deadline is the provider's own data, which Consul stores and never reads. A deadline counts
   from the send, so a write that takes long to apply lives that much less, which the caller's skew allowance covers
   (ADR-1008 rule 4).
7. **The expiry index and the sweep.** The transaction that writes a deadline also writes `_x/<bucket>/<digest>/` in the
   keyspace, whose value is the key's path: the bucket is the deadline in Unix seconds rounded up to a multiple of 10,
   the digest the base64url SHA-256 of the path. An instance's first such write in a keyspace also writes
   `<prefix>_x/<digest of the keyspace's path>/`, naming the keyspace. Every instance, every interval (5 seconds by
   default, the first sweep at a random point of the first interval so instances don't sweep in step, and turned off in
   the options), reads that registry, lists each keyspace's due buckets with `keys` and `separator=/`, and deletes each
   key past its deadline with a `delete-cas` on the index it read, with its entry, at most 64 operations per
   transaction; a set's member, whose set's count the transaction lowers, takes a `check-index` on the index it read and
   a `delete` instead, since a `delete-cas` of a member that is already gone applies and would lower the count again. An
   entry whose key is absent, or holds no deadline in the entry's bucket, such as a key deleted, cleared or rewritten
   before its deadline, is deleted alone, in a transaction whose `check-not-exists` or `check-index` finds the key as
   the sweep read it. A `delete-cas` or `check-index` that lost a race is ignored, so sweeps on several instances are
   harmless. The sweep's deletion raises the index, so a watch reports an expiry no later than the sweep (ADR-1043).
8. **Session-bound keys.** A key bound to a session has no deadline: its session holds it, and Consul deletes it when
   the session ends (ADR-1042).

## Options considered

| Force | A deadline on the caller's clock, with an index and a sweep | A Consul session per key | Consul sessions shared by deadline | A deadline with no sweep |
| --- | --- | --- | --- | --- |
| F1 prefix in one read | Keys under one prefix, whatever the lifetime | Same | Same | Same |
| F2 no shared path | Escaped segments, kind letters | Same | Same | Same |
| F3 revision per write | `ModifyIndex`, raised by every write | Same | Same | Same |
| F4 no shorter than asked, at 2 seconds | A deadline to the millisecond | A 10-second minimum, an end up to twice late | The same minimum, and the bucket's session starts first | A deadline to the millisecond |
| F5 cost per write | One transaction with its index entry | A session request before each write | One session per bucket, shared | One write |
| F6 bounded storage | A sweep deletes what is past | Consul deletes at the session's end | Consul deletes at the session's end | Expired keys pile up |
| F7 readable paths | Kind letters and escaped text, a digest only past 64 escaped characters | Same | Same | Same |

- **A deadline on the caller's clock, with an index and a sweep.** Chosen: it gives the kit's 2-second times to live,
  to the millisecond, needs one transaction per write, and reclaims storage within a sweep interval and a bucket. Its
  cost is that the caller's clock decides, which ADR-1008 rule 4's allowance covers, and an index entry per deadline.
- **A Consul session per key.** Rejected: the shortest time to live is 10 seconds, so the kit's 2 seconds are refused,
  an end may come up to twice late and restarts on a leader failover, every write needs a second request, since no
  transaction creates a session, which leaves orphan sessions when a write fails, and Consul's advice is to keep
  sessions few.
- **Consul sessions shared by deadline.** Rejected: a key would live as long as its bucket's session, counted from that
  session's creation, with the same minimum and the same lateness.
- **A deadline with no sweep.** Rejected: expired keys pile up for ever, and no watch ever sees an expiry.
- **Percent-escapes for segments.** Rejected: Consul decodes `%2F` into `/`, so a segment would split into two.
- **A digest for every segment.** Rejected: the paths would be unreadable to an operator (F7), though a long text
  segment, past 64 escaped characters, is a digest.

## Consequences

- An absent occurrence or claim is one transaction of three operations.
- An expired key stays until the sweep, at most an interval and a 10-second bucket past its deadline, though every
  read treats it as absent.
- A writer's clock skew lengthens or shortens what it writes, which ADR-1008 rule 4's allowance covers.
- Tests advance a `TimeProvider` and never wait for expiry, except for sessions
  ([ADR-1042](1042-consul-sessions-delete-what-they-hold-when-they-end-and-a-grants-fencing-token-is-its-keys-creation-index.md)).
- Every instance sweeps every registered keyspace, so a large cluster turns the sweep off on most nodes.
- You chose wrong if the sweep loads Consul at a consumer's scale. Then a record that replaces this one weighs a sweep
  claimed per keyspace.

## References

- [ADR-1008](1008-expiry-is-a-duration-on-the-providers-declared-clock-and-an-instant-becomes-one-at-the-caller-with-an-allowance-for-skew.md),
  [ADR-1012](1012-each-primitive-is-an-interface-whose-operations-are-named-with-the-guarantee-dimensions-they-carry.md),
  [ADR-1014](1014-records-carry-a-keyspace-wide-revision-and-watches-and-transactions-are-written-in-it.md),
  [ADR-1015](1015-occurrences-fail-closed-windows-align-to-the-epoch-and-notifications-number-each-topics-messages.md),
  [ADR-1024](1024-the-resp-provider-keeps-each-keyspace-in-one-cluster-slot-with-its-revision-beside-it.md),
  [ADR-1027](1027-resp-records-live-in-one-table-per-keyspace-indexed-by-digests-of-their-segments.md) and
  [ADR-1033](1033-postgresql-state-lives-in-tables-the-provider-migrates-shared-by-every-keyspace-with-each-keyspaces-revision-on-its-row.md),
  the RESP and PostgreSQL counterparts
- [ADR-1040](1040-the-consul-provider-runs-each-operation-as-one-request-one-transaction-or-a-bounded-loop-of-a-read-and-a-check-and-set.md),
  whose transactions write these keys,
  [ADR-1042](1042-consul-sessions-delete-what-they-hold-when-they-end-and-a-grants-fencing-token-is-its-keys-creation-index.md),
  whose sessions hold keys, and
  [ADR-1043](1043-consul-notifications-keep-a-topics-recent-messages-in-its-key-and-watches-diff-blocking-reads.md),
  whose watches read the index
- `src/NCode.Coordination.Abstractions/Keys/`: the keyspace's and the key's limits
- [Consul: KV store HTTP API](https://developer.hashicorp.com/consul/api-docs/kv), read 2026-11-29: the value size, the
  404 for an absent key, `recurse`, `keys` and `separator`, the index of a recursive read, an entry's indexes and
  `Flags`, and `cas`
- [Consul: Session HTTP API](https://developer.hashicorp.com/consul/api-docs/session), read 2026-11-29: the time to
  live's range, a session reaped up to twice its time to live late, and the `delete` behavior
- [Consul: Sessions and distributed locks overview](https://developer.hashicorp.com/consul/docs/automate/session), read
  2026-11-29: the time to live as a lower bound that restarts on a leader failover, and the advice to keep sessions few
- [Consul: Blocking queries](https://developer.hashicorp.com/consul/api-docs/features/blocking), read 2026-11-29 and
  2026-12-22: `index` and `wait`, the indexes that go backwards, and an index below 1 used as 1
- A test run on 2026-11-29 with `Invoke-WebRequest` against `hashicorp/consul:2.1.0` and `2.0.4`, one server each, on
  Docker Desktop for Windows: the `%2F` stored as `/`, keys ending in `/` and the 60,000-character key, the session's
  2-second time to live refused, and a recursive read's index after a deletion and a write elsewhere
