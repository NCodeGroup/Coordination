# Providers

What a provider is, the providers that are built, and how to write one. It is one of the concept pages of the
[architecture](../architecture.md).

## What a Provider Is

A provider is the implementation of the primitives over one server or one process. The composition creates it once, from
the factory its configurator adds, as an `ICoordinationProvider`:

- `Declaration` is what the provider declares: its primitives, their guarantees and the guarantees it defines.
- `GetPrimitiveService(Type)` returns the provider's implementation of a primitive's interface, such as
  `IOccurrenceService`, or null when it has none.
- `ProbeAsync` checks the server against what the provider declares: the vendor, the version and the server settings it
  can see. The composition calls it once, as the host starts and before any hosted service starts, and a check that
  doesn't hold fails it with a `CoordinationException`. A setting the probe can't see rests on the host, as Profiles and
  Probes says.

A provider is named for the protocol it speaks, not for a vendor, and carries a profile per vendor that states that
vendor's guarantees, settings and requirements. A provider declares each primitive either as supported, with the
guarantees it keeps, or as unsupported, with a reason. It never emulates a primitive with weaker guarantees than it
declares: a feature that requires a guarantee no bound provider declares is refused when the host starts. The
[guarantees](guarantees.md) page lists what each built provider declares, and the [composition](composition.md) page
shows how a host registers providers and binds them to primitives and keyspaces.

## Profiles and Probes

A provider whose protocol several servers speak carries a profile per vendor. `ProviderDeclaration.Profile` names the
profile, and the profile states the guarantees the vendor keeps and the server settings they need. The probe runs once,
as the host starts, and checks the vendor, the version and each server setting it can see that a declared guarantee
depends on; when one doesn't hold, it fails the start, so a host learns of the mismatch before any primitive runs. A
setting the probe can't see rests on the host: nothing at startup can tell a Garnet started without
`--lua-transaction-mode`, and the replication behind a host's own PostgreSQL profile is the host's to make true, as the
[RESP](../../src/NCode.Coordination.Resp/README.md#profiles) and
[PostgreSQL](../../src/NCode.Coordination.PostgreSql/README.md#profiles) READMEs say.

The RESP provider has two profiles:

- `valkey`, the default, for Valkey 7.2 or later.
- `garnet`, for Garnet 2.2.13 or later, started with `--lua --lua-transaction-mode`.

The PostgreSQL provider, for PostgreSQL 15 or later, has a profile per replication of its deployment:

- `postgresql-standalone`, for one server whose commits reach disk.
- `postgresql-asynchronous`, the default, for a primary whose standbys copy commits after it acknowledges them.
- `postgresql-synchronous`, for a primary that waits for a standby before it acknowledges a commit.

The etcd provider, for etcd 3.5 or later, has a profile per size of its cluster, and its probe counts the voting
members:

- `etcd-cluster`, the default, for three or more voting members.
- `etcd-single-member`, for one member, such as on a development machine.

The Consul provider, for Consul 2.0 or later, has a profile per size of its datacenter, and its probe counts the
servers:

- `consul-cluster`, the default, for three or more servers.
- `consul-single-server`, for one server, such as on a development machine.

A host whose service replicates in a way the probe cannot see passes a `PostgreSqlProfile` of its own. The provider
READMEs list what each profile declares and the settings its probe checks.

## The Built-in Providers

| Provider | Name | Package | Added with | Server and client |
| --- | --- | --- | --- | --- |
| In-process | `in-process` | NCode.Coordination | `AddInProcessProvider` | The process's memory, for one node or a test; its watches replay the last 1,024 changes of a keyspace |
| RESP | `resp` | NCode.Coordination.Resp | `AddRespProvider` | Valkey or Garnet, through StackExchange.Redis |
| PostgreSQL | `postgresql` | NCode.Coordination.PostgreSql | `AddPostgreSqlProvider` | PostgreSQL, through Npgsql, in tables of one schema that the provider migrates |
| etcd | `etcd` | NCode.Coordination.Etcd | `AddEtcdProvider` | etcd, through requests of its own to etcd's JSON gateway; it serves records, transactions, occurrences, counters, sequences, sets, sessions, membership, leases, semaphores, elections and claims, and its record watches and notifications arrive with the stories of [#35](https://github.com/NCodeGroup/Coordination/issues/35) |
| Consul | `consul` | NCode.Coordination.Consul | `AddConsulProvider` | Consul, through requests of its own to Consul's HTTP API; it serves no primitive until the stories of [#77](https://github.com/NCodeGroup/Coordination/issues/77) build them |

The [guarantees](guarantees.md) page lists what each provider declares. The READMEs of
[NCode.Coordination](../../src/NCode.Coordination/README.md),
[NCode.Coordination.Resp](../../src/NCode.Coordination.Resp/README.md),
[NCode.Coordination.PostgreSql](../../src/NCode.Coordination.PostgreSql/README.md),
[NCode.Coordination.Etcd](../../src/NCode.Coordination.Etcd/README.md) and
[NCode.Coordination.Consul](../../src/NCode.Coordination.Consul/README.md) give each provider's options,
profiles, primitives and limits, and the [RESP](../benchmarks/resp.md) and
[PostgreSQL](../benchmarks/postgresql.md) benchmarks measure those providers under load.

## Planned Providers

Two providers' primitives are planned and not all built:

- etcd, tracked by [#35](https://github.com/NCodeGroup/Coordination/issues/35), whose foundation,
  [#71](https://github.com/NCodeGroup/Coordination/issues/71), records and transactions,
  [#73](https://github.com/NCodeGroup/Coordination/issues/73), occurrences, counters, sequences and sets,
  [#72](https://github.com/NCodeGroup/Coordination/issues/72), and sessions, membership, leases, semaphores, elections
  and claims, [#74](https://github.com/NCodeGroup/Coordination/issues/74), are built, with stories
  [#75](https://github.com/NCodeGroup/Coordination/issues/75) and
  [#76](https://github.com/NCodeGroup/Coordination/issues/76) for its watches, notifications and fault runs.
- Consul, tracked by [#77](https://github.com/NCodeGroup/Coordination/issues/77), whose foundation,
  [#79](https://github.com/NCodeGroup/Coordination/issues/79), is built, with stories
  [#80](https://github.com/NCodeGroup/Coordination/issues/80) to
  [#84](https://github.com/NCodeGroup/Coordination/issues/84) for its primitives.

Both are for servers that keep sessions, leases and watches natively. Each may ship in a prerelease, and the first
stable release does not wait for either (ADR-1038, ADR-1046). The Consul package declares every primitive unsupported
until the story that builds it lands, and the etcd package serves every primitive but record watches and notifications,
which it declares unsupported until the story that builds them lands.

## Writing a Provider

A provider meets this contract, and adds one entry to the "What the Providers Declare" list of the
[guarantees](guarantees.md) page:

- It is a package named for its protocol, whose configurator is an `ICoordinationBuilder` extension and which needs only
  NCode.Coordination.Abstractions.
- It declares each primitive, with the full names of the guarantees it keeps, or as unsupported with a reason.
- Its probe checks the vendor, the version and every server setting it can see that a declared guarantee needs, and
  fails the start when one doesn't hold; its README names each such setting the probe can't see, which rests on the
  host.
- Its start fails when its connection doesn't use TLS, unless every endpoint it names is `localhost`, an address in
  127.0.0.0/8, `::1` or a Unix-domain socket, or the host sets the provider's `AllowUnencryptedConnections`
  ([ADR-1054](../decisions/1054-a-provider-refuses-a-connection-without-tls-unless-its-endpoints-are-local-or-the-host-allows-it.md)).
- It runs every operation in one atomic server step wherever the built providers do: one command or one Lua script on
  RESP ([ADR-1023](../decisions/1023-the-resp-provider-runs-each-operation-as-one-command-or-one-lua-script-and-never-as-a-client-side-transaction.md)),
  and one statement or one short transaction of constant SQL on PostgreSQL
  ([ADR-1032](../decisions/1032-the-postgresql-provider-runs-each-operation-as-one-statement-or-one-short-transaction-of-constant-sql.md)).
- It reports every failure as a `CoordinationException` and states `OutcomeUnknown` honestly, so a caller can tell a
  call that did not apply from one that may have.
- It logs each failure its background work catches, with an event id from a band of its own: 1000 to 1999 for
  NCode.Coordination, 2000 to 2999 for hosting, 3000 to 3999 for RESP, 4000 to 4999 for PostgreSQL, 5000 to 5999 for
  etcd and 6000 to 6999 for Consul. No entry carries a keyspace, key, topic or secret, since they can name a tenant or
  hold a credential.
- Its test project derives a sealed class from every contract suite of the conformance kit that its declarations call
  for (see Proving a Provider).
- Its dependencies are permissively licensed and used through their public API, as [ORIGINALITY](../../ORIGINALITY.md)
  requires.

## Proving a Provider

`NCode.Coordination.Testing` holds a contract suite per primitive, from `SessionContractTests` to
`NotificationContractTests`, and `ProviderContractTests` for the provider itself. A provider's test project derives a
sealed class from each suite and gives it a `ConformanceTarget`: the provider under test, a way to advance its clock and
a `DropConnections` delegate that ends its connections. The last two are optional, and a test that needs one is skipped
when the target has none.

- Each suite covers its primitive's operations, edge cases and expiry, and skips what the provider declares unsupported.
- Concurrent runs race three clients on each primitive, record every call and return as a history, and a checker
  searches each key's history for a linearization against the primitive's sequential specification.
- Delivery checkers hold notifications and record watches to their declared guarantee, at most once with gap
  detection or at most once.
- Fault runs pause a lease holder and drop connections.
- Each run checks only the guarantees the provider declares, so a provider ships only what the kit verifies for it.

The [README of NCode.Coordination.Testing](../../src/NCode.Coordination.Testing/README.md) shows a derived suite.

## Related Decisions

- [ADR-1002](../decisions/1002-primitives-declare-guarantees-and-the-composition-refuses-a-requirement-no-provider-meets.md): Primitives declare guarantees, and the composition refuses a requirement no provider meets
- [ADR-1003](../decisions/1003-providers-are-named-for-the-protocol-they-speak-and-carry-a-profile-per-vendor.md): Providers are named for the protocol they speak and carry a profile per vendor
- [ADR-1006](../decisions/1006-every-provider-passes-one-conformance-kit-that-checks-recorded-histories-against-each-guarantee.md): Every provider passes one conformance kit that checks recorded histories against each guarantee
- [ADR-1017](../decisions/1017-the-conformance-kit-is-a-set-of-xunit-contract-classes-a-providers-tests-derive-from.md): The conformance kit is a set of xUnit contract classes a provider's tests derive from
- [ADR-1019](../decisions/1019-concurrent-runs-record-histories-and-a-checker-searches-each-keys-history-for-a-linearization.md): Concurrent runs record histories, and a checker searches each key's history for a linearization
- [ADR-1035](../decisions/1035-the-providers-log-every-failure-their-background-work-catches-with-event-ids-of-their-own.md): The providers log every failure their background work catches, with event ids of their own
- [ADR-1038](../decisions/1038-the-consul-provider-may-ship-in-a-prerelease-and-the-first-stable-release-never-waits-for-it.md): The Consul provider may ship in a prerelease, and the first stable release never waits for it
- [ADR-1046](../decisions/1046-the-etcd-provider-may-ship-in-a-prerelease-and-the-first-stable-release-never-waits-for-it.md): The etcd provider may ship in a prerelease, and the first stable release never waits for it
- [ADR-1054](../decisions/1054-a-provider-refuses-a-connection-without-tls-unless-its-endpoints-are-local-or-the-host-allows-it.md): A provider refuses a connection without TLS unless its endpoints are local or the host allows it
