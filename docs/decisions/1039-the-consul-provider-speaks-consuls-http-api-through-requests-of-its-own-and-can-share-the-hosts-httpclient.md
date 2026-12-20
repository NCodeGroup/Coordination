# 1039. The Consul provider speaks Consul's HTTP API through requests of its own, and can share the host's HttpClient

- **Status:** Proposed
- **Date:** 2026-11-29
- **Deciders:** NCode Group

## Context

`NCode.Coordination.Consul` is the provider the design's package list gives last, after the RESP, PostgreSQL and etcd
providers ([Design: Packages](../designs/coordination.md#packages)), and its stories,
[#79](https://github.com/NCodeGroup/Coordination/issues/79) to
[#84](https://github.com/NCodeGroup/Coordination/issues/84) under
[#77](https://github.com/NCodeGroup/Coordination/issues/77), are built on the client that carries its requests. The
counterparts are the RESP provider's
([ADR-1022](1022-the-resp-provider-speaks-through-stackexchange-redis-and-can-share-the-hosts-connection.md)) and the
PostgreSQL provider's
([ADR-1031](1031-the-postgresql-provider-speaks-through-npgsql-and-can-share-the-hosts-data-source.md)). The client has
to meet these forces:

- **F1. Every supported server.** Consul 2.0 and 2.1, a single server or a cluster, with TLS and an ACL token.
- **F2. Every host.** Each runtime identifier a .NET host image targets, NativeAOT and trimming, with no native
  library to ship.
- **F3. Originality.** A permissive license on the package and every transitive dependency
  ([ADR-1009](1009-ci-checks-every-dependencys-license-and-no-snippet-scan-runs.md)), used through its public API and
  documentation only, with no file copied ([ORIGINALITY.md](../../ORIGINALITY.md)).
- **F4. Failures that say whether they took effect.** A `CoordinationException`'s `OutcomeUnknown` is false only when
  the provider knows the operation didn't apply
  ([ADR-1011](1011-an-operation-returns-its-outcome-and-throws-a-coded-failure-that-says-whether-it-may-have-taken-effect.md)
  rule 2), and the history checker relies on it.
- **F5. What the primitives need.** Key-value reads and writes with `cas`, `acquire` and `Flags`, recursive reads,
  transactions, sessions, blocking reads, the consistency modes, and the status and version endpoints.
- **F6. The host's own HTTP stack.** A host that already configures an `HttpClient`, with its client certificates, proxy
  and handler, can share it instead of opening another.
- **F7. Cost.** What the client costs to build, keep current and keep correct across Consul versions.
- **F8. One JSON stack.** The product serializes with System.Text.Json, and `build/BannedSymbols.txt` bans
  Newtonsoft.Json.

What Consul offers (read 2026-11-29; sources under References):

- **The key-value store.** A value holds up to 512 KB, and an absent key answers 404. An entry carries `CreateIndex`,
  `ModifyIndex`, `LockIndex`, `Flags`, `Session` and `Value`. A write answers `true` or `false`; `cas=0` writes only an
  absent key and `cas=N` only a key at `ModifyIndex` N. A recursive read answers every key under a prefix, with an
  `X-Consul-Index` that is the latest `ModifyIndex` in it.
- **Transactions.** `/v1/txn` applies up to 64 operations, all or nothing, and answers 200 when it applied them and
  409, with a list of errors naming each failed operation, when it rolled them back. A test run against Consul 2.0.4 and
  2.1.0 took 128 operations and refused 129 with 413; a write transaction gave its keys one `ModifyIndex`, a 409 listed
  every failed operation, and a permission refusal in one operation answered 409. A value of 524,289 bytes got 413.
- **Sessions.** A session's `TTL` lies between 10 and 86,400 seconds, and a test run showed a 2-second TTL refused with
  500. Destroying a session whose behavior is `delete` deleted its keys, and its renewal then answered 404, a key-value
  `acquire` 500, a transaction `lock` 409 and `check-session` on one of its keys 409.
- **Blocking reads.** A read with `index` and `wait` returns on a change or after the wait, which is 5 minutes by
  default and 10 at most, plus up to a sixteenth of it, with no guarantee of a change. A test run showed a read with an
  index above the current one waiting out its whole wait.
- **Consistency.** The `default` mode reads from the leader, with a short stale window at a leader change; `consistent`
  adds a quorum check and a round trip; `stale` reads from any server.
- **Access.** The token goes in the `X-Consul-Token` header, and a `?token=` parameter is logged. A test run with ACLs
  on and a default of deny showed no token refused with 403, and a token of `key_prefix "ncode-coordination/"
  { policy = "write" }` and `session_prefix "" { policy = "write" }` reading `/v1/agent/version` and `/v1/status/*`,
  writing under the prefix and creating sessions, with 403 from `/v1/agent/self` and from outside the prefix.
- **Rate limits.** With the request limiter enforcing, a test run showed refused writes answering 503 and storing
  nothing, and refused reads 429.
- **Versions.** Consul 2.0.0 was released on 2026-05-24; the community releases 2.1.0 (2026-10-22) and 2.0.4
  (2026-09-10) are the newest of their lines. Consul 1.22's support ends on 2026-10-31, and 2.y.x is supported to
  2028-04-30.

The candidates (read 2026-11-29 from nuget.org and HashiCorp's documentation; sources under References):

- **The `Consul` package**, 1.8.0, published 2026-03-20, under Apache-2.0, with about 73.7 million downloads. It targets
  `net461` and `netstandard2.0` and depends on Newtonsoft.Json 13.0.1 or later and Microsoft.CSharp 4.7.0 or later.
- **Requests of the product's own**, written from Consul's API reference over `HttpClient` and System.Text.Json.

## Decision

**`NCode.Coordination.Consul` speaks Consul's HTTP API through requests of its own, over `HttpClient` and
System.Text.Json, written from Consul's API reference. A host gives it an address and a token, and the provider owns
its `HttpClient`, or hands it the host's. No client package and no HTTP type reach a contract.**

1. **No client package.** The provider references no package beyond those `NCode.Coordination` references. It
   serializes through System.Text.Json source-generated contexts, so it trims and runs under NativeAOT. Its requests are
   key-value `GET`, `PUT` and `DELETE`, `/v1/txn`, `/v1/session/create`, `renew`, `destroy` and `info`,
   `/v1/status/leader` and `peers`, and `/v1/agent/version`.
2. **The configurator.** `AddConsulProvider`, bound by the name `consul`
   ([ADR-1003](1003-providers-are-named-for-the-protocol-they-speak-and-carry-a-profile-per-vendor.md) rule 3), takes an
   address, an ACL token, an optional datacenter (`dc`), the key prefix (ADR-1041) and options, or a factory returning
   the host's `HttpClient`, which the provider never disposes. The token goes in `X-Consul-Token`, never in a URL. The
   address uses `https`, or `http` to a loopback host, unless the option `AllowUnencryptedHttp` allows plain HTTP for
   local development ([Design: Security Analysis](../designs/coordination.md#security-analysis)). A client the provider
   builds uses `SocketsHttpHandler` with a bounded pooled-connection lifetime, so it follows DNS changes. A host's
   client brings its certificates and proxy, and its `Timeout` must be infinite or exceed rule 6's longest request, or
   the start fails. The provider sends no Enterprise namespace or partition; the token's own apply. No contract
   references an HTTP type.
3. **One internal seam.** One internal layer builds every request, runs blocking reads and classifies failures. No
   primitive builds a request, so a change in Consul's API changes that layer only.
4. **Failures.** The seam throws `CoordinationException`s by status and exception type, never by message text:
   - A request that failed before it was sent (name resolution, connection, TLS) is `unavailable`, known not applied.
     A timeout or dropped connection after sending is `unavailable`, unknown for a write.
   - 403 is `access-denied`, 413 `limit-exceeded`, 400 `unsupported` and 429 `unavailable`, each known not applied.
   - 500, 503 and every other status are `unavailable`, unknown for a write, since the status alone doesn't say
     whether a write applied: 503 refused the writes the rate limiter dropped, and 500 an ended session's acquire.
   - A 409 from `/v1/txn` is the outcome its failed checks name (ADR-1040 rule 3).
   - A cancellation throws `OperationCanceledException`, unknown for a sent write (ADR-1011 rule 4).
   - A write whose outcome is unknown is never retried, and a test against a real server with injected faults proves
     each mapping.
5. **Consistency.** A read whose result an operation returns, or whose result decides an outcome no later check
   confirms, uses `consistent`. A read that only chooses the index a later check-and-set names uses `default`, since the
   check refuses a stale index. Blocking reads use `default`. No read uses `stale`.
6. **Timeouts.** Each request has a timeout from the options, 10 seconds by default. A blocking read waits for the
   options' `wait`, 50 seconds by default, far below Consul's 5 minutes so a proxy's idle timeout rarely cuts it, and
   its deadline is that wait, plus a sixteenth of it, plus the request timeout. It sends an index of at least 1, never
   above the last `X-Consul-Index` it read, since such a read waits out its whole wait.
7. **Profiles and the probe.** `ConsulCluster` declares `consistency.linearizable-across-failover` and
   `durability.durable` for three or more Raft peers, which commit every write on a quorum before answering;
   `ConsulSingleServer` declares `consistency.linearizable-until-failover` and `durability.durable` for one. Both
   declare expiry per ADR-1041 rule 6, delivery per ADR-1043 rule 9, `atomicity.across-partitions` for counters
   (ADR-1040 rule 7) and transactions unsupported. The probe (ADR-1003 rule 2) reads `/v1/agent/version` and refuses a
   version below 2.0, reads `/v1/status/leader` and refuses no leader, counts `/v1/status/peers` against the profile,
   writes and deletes a probe key under the prefix, and creates and destroys a session, so a token that lacks a
   permission fails the start. A dev-mode agent keeps state in memory; a host on one registers a profile of its own that
   declares `durability.volatile` (ADR-1003 rule 4).
8. **Versions.** The provider supports Consul 2.0 and later: 1.22's support ends on 2026-10-31 and 2.y.x is supported
   to 2028-04-30. 1.21.x is supported to 2027-04-30 only as a Consul Enterprise long-term support release, and the
   provider is built and tested on the community releases. Its tests run the oldest and the newest supported release,
   2.0.4 and 2.1.0, as one server and as a cluster of three; a later release joins the tests as its support begins.
9. **The ACL policy.** `key_prefix "<prefix>" { policy = "write" }` and `session_prefix "" { policy = "write" }`, which
   cover every request of rule 1; the package's readme gives it.
10. **Logging.** Event ids 6000 to 6999
    ([ADR-1035](1035-the-providers-log-every-failure-their-background-work-catches-with-event-ids-of-their-own.md)
    rule 2), leaving 5000 to 5999 to the etcd provider, which the design lists before it.

## Options considered

| Force | Requests of its own | `Consul` 1.8.0 |
| --- | --- | --- |
| F1 servers | What the conformance kit proves | Through the package's types |
| F2 hosts | Source-generated JSON, trims | `netstandard2.0`, reflection-based Newtonsoft.Json |
| F3 license | Nothing to check | Apache-2.0 plus its dependencies |
| F4 failure classification | Exact | Through its exceptions |
| F5 what the primitives need | A dozen endpoints to write | Through the package |
| F6 host's HTTP stack | The host's `HttpClient` | Its own client object |
| F7 cost | Requests and mapping, tested on real servers | A dependency to keep current |
| F8 one JSON stack | System.Text.Json | Newtonsoft.Json in every host |

- **Requests of its own.** Chosen: it meets every force, and F7's cost stays small for a dozen JSON endpoints, which
  the conformance run tests against real servers.
- **The `Consul` package.** Rejected: it fails F2 and F8, since it is a `netstandard2.0` library on reflection-based
  Newtonsoft.Json, which the product bans and which every host would carry, and it answers F4 only through its own
  exceptions.
- **No Consul provider.** Rejected: the design lists it, and
  [#77](https://github.com/NCodeGroup/Coordination/issues/77) builds it (G3).

## Consequences

- A host adds no client library, and one that already configures an `HttpClient` shares its certificates and proxy
  with the provider.
- A change in Consul's API changes the seam, and the rest of the provider stays as it is. Rule 3 keeps that true, and
  review holds the primitives to it.
- The failure mapping is tested in the conformance run
  ([#84](https://github.com/NCodeGroup/Coordination/issues/84)), against real servers with injected faults, not left to
  review.
- You chose wrong if keeping the requests current costs more than a package would, or a status proves to mean more than
  one thing. Then a record that replaces this one weighs a package.

## References

- [Design: Packages](../designs/coordination.md#packages) and
  [Security Analysis](../designs/coordination.md#security-analysis)
- [ADR-1002](1002-primitives-declare-guarantees-and-the-composition-refuses-a-requirement-no-provider-meets.md),
  [ADR-1003](1003-providers-are-named-for-the-protocol-they-speak-and-carry-a-profile-per-vendor.md),
  [ADR-1009](1009-ci-checks-every-dependencys-license-and-no-snippet-scan-runs.md),
  [ADR-1011](1011-an-operation-returns-its-outcome-and-throws-a-coded-failure-that-says-whether-it-may-have-taken-effect.md),
  [ADR-1022](1022-the-resp-provider-speaks-through-stackexchange-redis-and-can-share-the-hosts-connection.md) and
  [ADR-1031](1031-the-postgresql-provider-speaks-through-npgsql-and-can-share-the-hosts-data-source.md), the RESP and
  PostgreSQL counterparts, and
  [ADR-1035](1035-the-providers-log-every-failure-their-background-work-catches-with-event-ids-of-their-own.md)
- [ADR-1041](1041-consul-state-lives-in-kv-paths-of-escaped-segments-revised-by-consuls-index-and-expired-on-the-callers-clock.md),
  whose key prefix the configurator takes
- [ADR-1040](1040-the-consul-provider-runs-each-operation-as-one-request-one-transaction-or-a-bounded-loop-of-a-read-and-a-check-and-set.md):
  The Consul provider runs each operation as one request, one transaction or a bounded loop of a read and a
  check-and-set.
- [ADR-1043](1043-consul-notifications-keep-a-topics-recent-messages-in-its-key-and-watches-diff-blocking-reads.md):
  Consul notifications keep a topic's recent messages in its key, and watches diff blocking reads. The failures,
  profiles and blocking reads cite the rules of ADR-1040 and ADR-1043.
- [Consul: KV store HTTP API](https://developer.hashicorp.com/consul/api-docs/kv), read 2026-11-29: value size, 404 for
  an absent key, `recurse`, the entry's indexes and `Flags`, `cas`, and the index of a recursive read
- [Consul: Transactions HTTP API](https://developer.hashicorp.com/consul/api-docs/txn), read 2026-11-29: all or
  nothing, 200 and 409, the 64-operation limit, and the key-value verbs
- [Consul: Session HTTP API](https://developer.hashicorp.com/consul/api-docs/session), read 2026-11-29: `TTL`
  bounds, `Behavior`, `LockDelay`, and the create, `renew`, destroy and info endpoints
- [Consul: Blocking queries](https://developer.hashicorp.com/consul/api-docs/features/blocking), read 2026-11-29:
  `index` and `wait`, the extra sixteenth of the wait, and an index that goes backwards
- [Consul: Consistency modes](https://developer.hashicorp.com/consul/api-docs/features/consistency), read 2026-11-29:
  `default`, `consistent` and `stale`
- [Consul: HTTP API structure](https://developer.hashicorp.com/consul/api-docs/api-structure), read 2026-11-29: the
  `X-Consul-Token` header, never `?token=`, and TLS
- [Consul: ACL rules](https://developer.hashicorp.com/consul/docs/reference/acl/rule), read 2026-11-29: `key_prefix`
  and `session_prefix`
- [Consul: Status HTTP API](https://developer.hashicorp.com/consul/api-docs/status) and
  [Agent HTTP API](https://developer.hashicorp.com/consul/api-docs/agent), read 2026-11-29: `/v1/status/leader`,
  `/v1/status/peers` and `/v1/agent/version`
- [Consul: Agent configuration](https://developer.hashicorp.com/consul/docs/reference/agent/configuration-file/general),
  read 2026-11-29: `kv_max_value_size` and `txn_max_req_len`
- [Consul: Agent traffic rate limiting](https://developer.hashicorp.com/consul/docs/manage/rate-limit), read
  2026-11-29: the request limiter's modes
- [Consul 2.0.x release notes](https://developer.hashicorp.com/consul/docs/release-notes/consul/v2_0_x), read
  2026-11-29: the version scheme and the end-of-support dates
- [Consul: Long Term Support](https://developer.hashicorp.com/consul/docs/upgrade/lts), read 2026-11-29: long-term
  support releases are Consul Enterprise's alone
- [HashiCorp releases API](https://api.releases.hashicorp.com/v1/releases/consul), read 2026-11-29: the community
  releases and their dates
- [nuget.org](https://www.nuget.org/) APIs, read 2026-11-29: the `Consul` package's version, date, license, downloads,
  target frameworks and dependencies
- A test run on 2026-11-29 with `Invoke-WebRequest` against `hashicorp/consul:2.1.0` and `2.0.4`, one server each, with
  ACLs on and a default of deny, and with the request limiter enforcing, on Docker Desktop for Windows: the token's
  reach, the transaction limits, the 524,289-byte value, the 2-second session TTL, the ended session's refusals, the
  blocking read above the current index and the limiter's 503 and 429
- Issues [#77](https://github.com/NCodeGroup/Coordination/issues/77) and
  [#78](https://github.com/NCodeGroup/Coordination/issues/78)
