# 1045. The etcd provider speaks etcd's JSON gateway through requests of its own, and can share the host's HttpClient

- **Status:** Proposed
- **Date:** 2026-11-29
- **Deciders:** NCode Group

## Context

`NCode.Coordination.Etcd` is the provider the design's package list gives after the RESP and PostgreSQL providers
([Design: Packages](../designs/coordination.md#packages)), and its stories,
[#71](https://github.com/NCodeGroup/Coordination/issues/71) to
[#76](https://github.com/NCodeGroup/Coordination/issues/76) under
[#35](https://github.com/NCodeGroup/Coordination/issues/35), are built on the client that carries its requests. The
design leaves the choice open as its question Q2, whether the provider takes a permissively licensed .NET client package
or writes its own gRPC messages ([Design: Open Questions](../designs/coordination.md#open-questions)). The counterparts
are the RESP provider's
([ADR-1022](1022-the-resp-provider-speaks-through-stackexchange-redis-and-can-share-the-hosts-connection.md)), the
PostgreSQL provider's
([ADR-1031](1031-the-postgresql-provider-speaks-through-npgsql-and-can-share-the-hosts-data-source.md)) and the Consul
provider's
([ADR-1039](1039-the-consul-provider-speaks-consuls-http-api-through-requests-of-its-own-and-can-share-the-hosts-httpclient.md)).
The client has to meet these forces:

- **F1. Every supported server.** etcd 3.5 to 3.7, one member or a cluster, with TLS and role-based access.
- **F2. Every host.** Each runtime identifier a .NET host image targets, NativeAOT and trimming, with no native
  library to ship.
- **F3. Originality.** A permissive license on the package and every transitive dependency
  ([ADR-1009](1009-ci-checks-every-dependencys-license-and-no-snippet-scan-runs.md)), used through its public API and
  documentation only, with no file copied, interface definitions included ([ORIGINALITY.md](../../ORIGINALITY.md)).
- **F4. Failures that say whether they took effect.** A `CoordinationException`'s `OutcomeUnknown` is false only when
  the provider knows the operation didn't apply
  ([ADR-1011](1011-an-operation-returns-its-outcome-and-throws-a-coded-failure-that-says-whether-it-may-have-taken-effect.md)
  rule 2), and the history checker relies on it.
- **F5. What the primitives need.** Ranges, puts, deletes, transactions with compares on values, leases and ranges,
  nested transactions, leases, watches from a revision, authentication, and the status and member list.
- **F6. The host's own HTTP stack.** A host that already configures an `HttpClient`, with its client certificates, proxy
  and handler, can share it instead of opening another.
- **F7. Cost.** What the client costs to build, keep current and keep correct across etcd versions.
- **F8. Resumes and retries the provider decides itself.** The provider knows what a lost connection or a failed call
  means for a primitive, so no client hides one.

What etcd offers (read 2026-11-29; sources under References):

- **The services.** The API reference lists the services KV, Lease, Watch, Auth, Maintenance and Cluster, and each
  message's fields by name, type and meaning, without field numbers. A range takes `key`, `range_end` (the key plus one
  for a prefix), `limit`, `revision`, `serializable`, `count_only` and `min_mod_revision`; a put takes `lease`,
  `prev_kv` and `ignore_lease`; a delete range takes `prev_kv`. A compare takes `result`, a `target` (`VERSION`,
  `CREATE`, `MOD`, `VALUE` or `LEASE`) and a `range_end`, which compares every key of a range. A transaction operation
  is a range, a put, a delete range or a nested transaction. A watch create takes `start_revision`, inclusive,
  `progress_notify` and `prev_kv`. Every response header carries the store's `revision`.
- **The JSON gateway.** The gateway translates HTTP and JSON into etcd's gRPC calls, offered for languages without gRPC
  support. It takes the proto3 JSON mapping of the reference's messages, with keys and values in base64, and etcd 3.5
  and later serve only `/v3/*`. The token from `/v3/auth/authenticate` goes in the `Authorization` header. The gateway
  doesn't support TLS Common Name authentication. A failure is an HTTP status and a body with `code` and `message`, and
  from 3.6 on the body has no top-level `error` field.
- **The ProtoJSON format.** Field names are in lowerCamelCase, integers of 64 bits are strings, bytes are base64, and
  fields at their default value are left out.
- **Guarantees.** Completed operations are durable and strictly serializable, and reads are linearizable unless
  `serializable` is set. A watch's events are ordered, unique, reliable within the history window, atomic per revision
  and resumable from the last revision received. A client may not know whether an operation completed after a timeout,
  and etcd may abort operations at a leader election without answering them.
- **Defaults.** A request is at most 1,572,864 bytes (`--max-request-bytes`), a transaction holds 128 operations
  (`--max-txn-ops`), `--auth-token` is `simple` with `--auth-token-ttl` 300 seconds, `--election-timeout` is 1,000 ms
  and `--client-cert-auth` is false.
- **Access.** Users and roles hold key and range permissions, and Common Name authentication needs
  `--client-cert-auth`.
- **Versions.** The project supports the current minor version and the two before it, 3.7, 3.6 and 3.5, and 3.5 leaves
  support when 3.8 is released. The newest releases of those lines are 3.7.4 (2026-11-19), 3.6.17 (2026-11-18) and
  3.5.36 (2026-11-18).
- **A test run on 2026-11-29** against `quay.io/coreos/etcd` `v3.7.4`, `v3.6.17` and `v3.5.36`, one member each, and a
  cluster of three `v3.7.4` members, found that:
  - **Gateway.** Every release served `/v3/*` on its client port with no flag. Responses named some fields as the
    reference does (`create_revision`, `raft_term`) and others in lowerCamelCase (`dbSize`, `grantedTTL`); a request
    took `count_only` and `countOnly` alike and ignored a field it didn't know; and a field at its default value was
    left out, such as `succeeded` when false and `TTL` when 0.
  - **Limits.** A transaction took 128 compares, and 128 operations in each branch at once, and 129 of either got 400
    with `code` 3, as did a key written twice in a branch. A 1,500,000-byte value was stored, a 1,572,864-byte value
    and a transaction of 24 values of 65,536 bytes got 400 with `code` 3, and a transaction of 64 such values got 429
    with `code` 8 and a gRPC limit of 2,097,152 bytes, the request limit plus 512 KiB.
  - **Leases.** A lease asked for 0 or 1 second was granted 2, and 9,000,000,001 seconds got 400 with `code` 11. A
    keep-alive answered one result and ended its stream. A keep-alive of an expired lease answered 200 without `TTL`,
    its time-to-live `TTL` was -1, its revoke got 404 with `code` 5, and a put or transaction naming it got 404 with
    `code` 5, a transaction only when the branch it chose held that put.
  - **Authentication.** With authentication on (3.7.4), a request without a token got 400 with `code` 3, and so did a
    wrong password. A user whose role had `READWRITE` on [`ncode-coordination/`, `ncode-coordination0`) wrote inside
    it, got 403 with `code` 7 outside it and for a transaction with one key outside it, granted, kept alive and revoked
    leases, read the status and the member list, and got 403 for a compaction. A garbled token and the token of a
    deleted user got 401 with `code` 16.
  - **Failure bodies.** 3.5.36's added `error` beside `code` and `message`, with the same statuses.
  - **A cluster.** With two of three members paused, the third answered a linearizable range with 503 and `code` 14,
    and a put and a lease grant with 504 and `code` 4, each after 7 seconds, a serializable range at once, and its
    status with `errors` naming no leader and no `leader` field.

The candidates (read 2026-11-29 from nuget.org and the package's documentation; sources under References):

- **The `dotnet-etcd` package**, 11.0.0, published 2026-11-16, under MIT, with about 2.47 million downloads and one
  owner. It targets `net8.0` to `net11.0` and depends on Google.Api.CommonProtos, Google.Protobuf, Grpc.Net.Client and
  Microsoft.Extensions.DependencyInjection. Its versions 8.1.0 (2025-12-21), 9.0.1 (2026-06-30), 10.0.0 (2026-11-07) and
  11.0.0 are three major versions in eleven months. Its documentation says it is generated from etcd 3.7.3's API
  definitions, retries a call to an unavailable server up to 5 times with exponential back-off by default,
  re-establishes watches transparently after a lost connection, and reports failures as `RpcException` with a gRPC
  status code.
- **gRPC messages of the provider's own**, over Grpc.Net.Client. The published reference gives no field numbers for
  several messages the provider needs, so they would come from etcd's `.proto` or generated Swagger files, which
  [ORIGINALITY.md](../../ORIGINALITY.md) rules out opening.
- **Requests of the provider's own to the JSON gateway**, over `HttpClient` and System.Text.Json, written from the
  reference and the ProtoJSON format.

## Decision

**`NCode.Coordination.Etcd` speaks etcd's JSON gateway through requests of its own, over `HttpClient` and
System.Text.Json, written from etcd's API reference and the ProtoJSON format. A host gives it its endpoints and a user,
and the provider owns its `HttpClient`, or hands it the host's. No client package and no HTTP type reach a
contract.**

1. **No client package.** The provider references no package beyond those `NCode.Coordination` references. It
   serializes through System.Text.Json source-generated contexts, so it trims and runs under NativeAOT. Its requests are
   `/v3/kv/range`, `put`, `deleterange` and `txn`, `/v3/lease/grant`, `revoke`, `keepalive` and `timetolive`,
   `/v3/watch`, `/v3/auth/authenticate`, `/v3/maintenance/status` and `/v3/cluster/member/list`. Integers of 64 bits
   travel as strings, keys and values in base64, and a field at its default value may be absent. The reader accepts
   each field under the name the server writes, since the gateway writes some in lowerCamelCase.
2. **The configurator.** `AddEtcdProvider`, bound by the name `etcd`
   ([ADR-1003](1003-providers-are-named-for-the-protocol-they-speak-and-carry-a-profile-per-vendor.md) rule 3), takes
   one or more endpoint URLs, an optional user name and password, the key prefix (ADR-1047) and options, or a factory
   returning the host's `HttpClient`, which the provider never disposes. Each endpoint uses `https`, or `http` to a
   loopback host, unless the option `AllowUnencryptedHttp` allows plain HTTP for local development
   ([Design: Security Analysis](../designs/coordination.md#security-analysis)). The provider authenticates with the
   user's name and password and sends the token in `Authorization`; it never puts the password or the token in a URL or
   a log. A client certificate secures the transport through the host's client, but never authenticates a user, since
   the gateway doesn't support Common Name authentication. A client the provider builds uses `SocketsHttpHandler` with a
   bounded pooled-connection lifetime. A host's client's `Timeout` must be infinite, since watch streams stay open
   (ADR-1049), or the start fails.
3. **One internal seam.** One internal layer builds every request, picks the endpoint, runs watch streams and
   keep-alives and classifies failures. No primitive builds a request.
4. **Endpoints.** Requests go to the current endpoint. A request that fails as `unavailable` moves the next request to
   the next endpoint, in order. The seam sends a write once.
5. **Failures**, by HTTP status and the body's `code`, never by message text, alike on 3.5's body with `error`:
   - A request not sent (name resolution, connection, TLS) is `unavailable`, known not applied. A timeout or a dropped
     connection after sending is `unavailable`, unknown for a write.
   - 400 is `limit-exceeded`, known not applied: etcd answers 400 for a request over its operation, size or lease
     limits, which ADR-1046's checks keep the provider from sending, so it means the server's limits are below the
     options'. A server that wants a user the provider wasn't given also answers 400; the probe (rule 8) finds it at
     the start.
   - 401 makes the seam authenticate again once and send the request again, since a refused token applied nothing
     (simple tokens last 300 seconds). A second 401 is `access-denied`. 403 is `access-denied`, known not applied.
   - 404 means the lease the request names is gone, known not applied. ADR-1047 and ADR-1048 say what each operation
     makes of it.
   - 429 is `unavailable`, known not applied: etcd refused it, as for a request over its gRPC limit or a space alarm.
   - 503, 504, 500 and every other status are `unavailable`, unknown for a write, since a write may commit after a
     timeout and etcd may abort it at a leader election without answering.
   - A cancellation throws `OperationCanceledException`, unknown for a sent write (ADR-1011 rule 4).
   - A write whose outcome is unknown is never sent again, and a test against a real server with injected faults proves
     each mapping.
6. **Consistency.** Every read is linearizable. None sets `serializable`, which answers from a member without a leader.
7. **Timeouts.** Each request has a timeout from the options, 10 seconds by default, above the 7 seconds a member
   without a leader took to refuse, so the server's answer comes first. Watch streams have none; ADR-1049's periodic
   check finds one that stops answering.
8. **Profiles and the probe.** `EtcdCluster` declares `consistency.linearizable-across-failover` and
   `durability.durable` for three or more voting members, which commit every write on a quorum; `EtcdSingleMember`
   declares `consistency.linearizable-until-failover` and `durability.durable` for one. Both declare
   `expiry.server-clock` (ADR-1047), `atomicity.across-partitions` for counters and transactions (ADR-1046 rule 7) and
   delivery per ADR-1049 rule 10. The probe (ADR-1003 rule 2) authenticates when it has a user, reads
   `/v3/maintenance/status` and refuses a version below 3.5 and a member with `errors` or no `leader`, counts the voting
   members of a linearizable member list, learners left out, against the profile, writes and deletes a probe key under
   the prefix, and grants and revokes a lease.
9. **Versions.** The provider supports each release etcd supports, 3.5, 3.6 and 3.7. Its tests run the oldest and the
   newest, 3.5.36 and 3.7.4, as one member and as a cluster of three. When etcd 3.8 is released, 3.5 leaves support, and
   the tests move to 3.6 and the newest release.
10. **Permissions.** A user whose role has `READWRITE` on the range of the key prefix, [prefix, prefix plus one),
    covers every request of rule 1; the package's readme gives the role.
11. **Logging.** Event ids 5000 to 5999
    ([ADR-1035](1035-the-providers-log-every-failure-their-background-work-catches-with-event-ids-of-their-own.md)
    rule 2), as ADR-1039 rule 10 leaves them.

## Options considered

| Force | Gateway requests of its own | `dotnet-etcd` 11.0.0 | gRPC messages of its own |
| --- | --- | --- | --- |
| F1 servers | What the conformance kit proves | Its CI runs 3.5 and 3.7 | What the conformance kit proves |
| F2 hosts | Source-generated JSON, trims | Not stated by its documentation | Google.Protobuf, trims |
| F3 originality | Nothing to check | MIT plus its dependencies | Field numbers the reference doesn't publish for every message needed, which only etcd's `.proto` and Swagger files hold |
| F4 failure classification | Exact, by status and code | `RpcException` codes, after its retries | Exact, by gRPC code |
| F5 what the primitives need | A dozen endpoints to write | Every RPC | A dozen messages |
| F6 host's HTTP stack | The host's `HttpClient` | A channel it builds | A host channel |
| F7 cost | Requests and mapping | A dependency with three major versions in eleven months | Messages and mapping |
| F8 resumes and retries | The provider's | Retries and watch re-creation on by default | The provider's |

- **Gateway requests of its own.** Chosen: it meets every force. Its costs are a JSON hop in the server, one HTTP
  stream per watch, no Common Name authentication, and an unknown field ignored by the server, so the tests check
  every field the provider writes.
- **The `dotnet-etcd` package.** Rejected: its retries and its transparent watch re-creation would hide whether a write
  applied and what a watch missed (F8 and F4), unless turned off in ways only its source confirms, and its release pace
  makes it a dependency to keep current (F7).
- **gRPC messages of its own.** Rejected: the reference publishes no field numbers for several messages the provider
  needs, and only etcd's `.proto` and Swagger files hold them (F3).
- **No etcd provider.** Rejected: the design lists it, and [#35](https://github.com/NCodeGroup/Coordination/issues/35)
  builds it (G3).

## Consequences

- A host adds no client library, and one that already configures an `HttpClient` shares its certificates and proxy with
  the provider.
- A change in etcd's API changes the seam, and the rest of the provider stays as it is. Rule 3 keeps that true, and
  review holds the primitives to it.
- The failure mapping is tested in the conformance run
  ([#76](https://github.com/NCodeGroup/Coordination/issues/76)), against real servers with injected faults, not left to
  review.
- etcd's documentation offers the gateway for languages without gRPC, so the provider depends on etcd keeping it, which
  `/v3/*` has done since 3.4.
- You chose wrong if the gateway stalls or drops watch streams that gRPC keeps, or a status proves to mean more than
  one thing. Then a record that replaces this one weighs a package.

## References

- [Design: Packages](../designs/coordination.md#packages),
  [Security Analysis](../designs/coordination.md#security-analysis) and
  [Open Questions](../designs/coordination.md#open-questions)
- [ADR-1002](1002-primitives-declare-guarantees-and-the-composition-refuses-a-requirement-no-provider-meets.md),
  [ADR-1003](1003-providers-are-named-for-the-protocol-they-speak-and-carry-a-profile-per-vendor.md),
  [ADR-1009](1009-ci-checks-every-dependencys-license-and-no-snippet-scan-runs.md),
  [ADR-1011](1011-an-operation-returns-its-outcome-and-throws-a-coded-failure-that-says-whether-it-may-have-taken-effect.md),
  [ADR-1022](1022-the-resp-provider-speaks-through-stackexchange-redis-and-can-share-the-hosts-connection.md),
  [ADR-1031](1031-the-postgresql-provider-speaks-through-npgsql-and-can-share-the-hosts-data-source.md) and
  [ADR-1039](1039-the-consul-provider-speaks-consuls-http-api-through-requests-of-its-own-and-can-share-the-hosts-httpclient.md),
  the RESP, PostgreSQL and Consul counterparts, and
  [ADR-1035](1035-the-providers-log-every-failure-their-background-work-catches-with-event-ids-of-their-own.md)
- [ADR-1046](1046-the-etcd-provider-runs-each-operation-as-one-request-or-a-bounded-loop-of-a-read-and-a-conditional-transaction.md),
  [ADR-1047](1047-etcd-state-lives-in-keys-of-escaped-segments-revised-by-the-store-revision-and-expired-by-shared-leases.md),
  [ADR-1048](1048-etcd-sessions-are-leases-that-end-what-they-bind-and-a-grants-fencing-token-is-its-keys-creation-revision.md)
  and
  [ADR-1049](1049-etcd-notifications-are-numbered-by-their-topic-keys-version-and-watches-resume-from-the-last-revision-delivered.md),
  whose rules the failures, profiles, key prefix and watch streams cite
- [etcd: API reference](https://etcd.io/docs/v3.7/dev-guide/api_reference_v3/), read 2026-11-29: the services and each
  message's fields by name, type and meaning, without field numbers
- [etcd: Why gRPC gateway](https://etcd.io/docs/v3.7/dev-guide/api_grpc_gateway/), read 2026-11-29: the JSON gateway,
  its proto3 JSON mapping, `/v3/*`, the `Authorization` header, no Common Name authentication and its failure bodies
- [etcd: etcd API](https://etcd.io/docs/v3.7/learning/api/), read 2026-11-29: revisions, transactions, watch events and
  leases
- [etcd: KV API guarantees](https://etcd.io/docs/v3.7/learning/api_guarantees/), read 2026-11-29: durability,
  linearizable reads, watch guarantees, and the unknown outcome after a timeout or a leader election
- [etcd: Configuration options](https://etcd.io/docs/v3.7/op-guide/configuration/), read 2026-11-29: the defaults of
  `--max-txn-ops`, `--max-request-bytes`, `--auth-token`, `--auth-token-ttl`, `--election-timeout` and
  `--client-cert-auth`
- [etcd: System limits](https://etcd.io/docs/v3.7/dev-guide/limit/), read 2026-11-29: the request size limit
- [etcd: Maintenance](https://etcd.io/docs/v3.7/op-guide/maintenance/), read 2026-11-29: the space alarm that leaves
  the cluster accepting only reads and deletes
- [etcd: Role-based access control](https://etcd.io/docs/v3.7/op-guide/authentication/rbac/), read 2026-11-29: users,
  roles, key and range permissions, and Common Name authentication
- [etcd: Versioning](https://etcd.io/docs/v3.7/op-guide/versioning/), read 2026-11-29: the supported minor versions and
  when 3.5 leaves support
- [etcd releases](https://github.com/etcd-io/etcd/releases), the release list only, read 2026-11-29: 3.7.4, 3.6.17 and
  3.5.36 and their dates
- [Protocol Buffers: ProtoJSON format](https://protobuf.dev/programming-guides/json/), read 2026-11-29: field names,
  64-bit integers, bytes and default values
- [nuget.org](https://www.nuget.org/) APIs, read 2026-11-29: the `dotnet-etcd` package's versions, dates, license,
  downloads, target frameworks and dependencies
- The `dotnet-etcd` readme and its documentation pages
  [client initialization](https://github.com/shubhamranjan/dotnet-etcd/blob/master/docs/client-initialization/index.md)
  and [watch](https://github.com/shubhamranjan/dotnet-etcd/blob/master/docs/watch/index.md), documentation files only,
  read 2026-11-29: the API definitions it is generated from, its retry policy, its watch re-creation and its failures
- A test run on 2026-11-29 with `Invoke-WebRequest` and `HttpClient` against `quay.io/coreos/etcd` `v3.7.4`, `v3.6.17`
  and `v3.5.36`, one member each, and a cluster of three `v3.7.4` members, on Docker Desktop for Windows, Linux engine
  29.8.2: the gateway's field names, the operation, size and lease limits, the lease and keep-alive answers, the
  authentication and permission answers, 3.5's failure bodies and the cluster's answers with two members paused
- Issues [#35](https://github.com/NCodeGroup/Coordination/issues/35) and
  [#70](https://github.com/NCodeGroup/Coordination/issues/70)
