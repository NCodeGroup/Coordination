# 1044. A provider's benchmark is a load harness of its own, run on demand against servers in Docker

- **Status:** Proposed (amended by 1052)
- **Date:** 2026-11-29
- **Deciders:** NCode Group

## Context

Several provider decision records name a measure under load as what would show them wrong:
[ADR-1024](1024-the-resp-provider-keeps-each-keyspace-in-one-cluster-slot-with-its-revision-beside-it.md) one
keyspace's load,
[ADR-1025](1025-resp-notifications-and-watches-are-numbered-in-the-writing-script-published-over-pubsub-and-resync-on-any-doubt.md)
resyncs under normal load,
[ADR-1027](1027-resp-records-live-in-one-table-per-keyspace-indexed-by-digests-of-their-segments.md),
[ADR-1028](1028-resp-ownership-state-lives-in-fixed-keys-per-keyspace-bound-to-sessions-through-one-index.md) and
[ADR-1029](1029-resp-watches-read-each-written-record-from-the-table-and-membership-events-name-their-group.md) the cost
of a table, an ownership index and a watch, and
[ADR-1032](1032-the-postgresql-provider-runs-each-operation-as-one-statement-or-one-short-transaction-of-constant-sql.md),
[ADR-1034](1034-postgresql-notifications-and-watches-are-numbered-in-the-writing-transaction-kept-in-a-bounded-log-and-woken-by-notify.md)
and
[ADR-1040](1040-the-consul-provider-runs-each-operation-as-one-request-one-transaction-or-a-bounded-loop-of-a-read-and-a-check-and-set.md)
the cost of a statement, a log and a request. The conformance kit proves a provider's guarantees; it does not measure
what they cost, so nothing shows whether those records were chosen wrong.

The first consumer's hottest paths are occurrences (a DPoP proof's `jti`), records (sessions by compare-and-swap),
counters (rate limits), leases (refresh) and notifications (settings changes). A benchmark that drives those paths
through the composition measures what the consumer pays.

Numbers taken on a shared CI runner vary with the runner's neighbours, so a number is comparable only with another
taken on the same machine.

## Decision

**Each provider has a benchmark of its own: a console project that drives the provider through the composition with
concurrent callers against servers in Docker or against endpoints it is given, run on demand and never in the gate,
whose results `docs/benchmarks/` records.**

1. **One project per provider.** The benchmark is `benchmarks/NCode.Coordination.<Provider>.Benchmarks`, in the
   solution so the gate builds it, with `IsPackable` false. Its tests are
   `tests/NCode.Coordination.<Provider>.Benchmarks.Tests`. It adds no package that `Directory.Packages.props` doesn't
   already pin, so the license check meets nothing new.
2. **The consumer's path.** The benchmark registers the provider as a host does: `AddCoordination`, the provider's
   configurator and a binding, then takes the primitives' interfaces from dependency injection. It therefore measures
   the scripts or statements, the client, the routing and the telemetry together.
3. **A closed loop.** N callers (32 by default) each start their next operation when the last one returns. A warm-up
   runs first, then a measured window; an operation counts only when it starts and ends inside the window. Throughput
   is the counted operations over the window, and latency is the nearest-rank p50, p90, p99 and max of the counted
   operations. A coordination failure counts as an error and the run goes on; any other exception ends the run.
4. **Workloads.** The workloads are the measures the provider's records name and the first consumer's hottest paths. A
   workload for a subscriber reports the messages sent, the messages delivered and the resyncs after the first.
5. **Servers.** The benchmark starts the servers from the images the provider's tests pin, once per run, or takes the
   endpoints of servers that already run.
6. **A recorded run.** `docs/benchmarks/<provider>.md` records a run's command, settings, machine, images and table, and
   what the run says about the condition of each record that names a measure.
7. **A smoke test, and no threshold.** A test in the benchmark's test project runs every workload briefly in the gate,
   so the harness keeps working. No threshold applies to any number.

## Options considered

- **BenchmarkDotNet.** Rejected: it is built to time one method's invocations on one thread. Concurrent callers would
  need workers of our own inside each invocation, and it could not see those workers' per-operation latencies. It also
  adds a dependency tree to license-check.
- **The servers' own load tools.** Rejected: they measure the server's commands, not the provider's scripts, client and
  composition.
- **Skipped tests in the provider's test project.** Rejected: the test runner runs other classes alongside them, the
  project's fixture starts servers the benchmark doesn't need, and [#54](https://github.com/NCodeGroup/Coordination/issues/54)
  asks for a project of its own.
- **An open loop at a fixed arrival rate.** Not chosen while no consumer states a rate: a closed loop's concurrency
  matches a host's concurrent requests, each awaiting its call.
- **A regression threshold in CI.** Rejected: on shared runners it fails at random.

## Consequences

- Numbers compare only within one machine, which each recorded run names.
- A closed loop waits for each answer, so past saturation its latencies leave out the time a request arriving at a
  fixed rate would queue (Kleppmann, chapter 1). You chose wrong if a consumer needs latency at a given request rate;
  an open-loop mode is then added.
- The PostgreSQL ([#54](https://github.com/NCodeGroup/Coordination/issues/54)), Consul and etcd benchmarks take the
  same shape.
- The gate runs a smoke test of a few seconds per provider.

## References

- [#37](https://github.com/NCodeGroup/Coordination/issues/37) and
  [#54](https://github.com/NCodeGroup/Coordination/issues/54).
- [ADR-1024](1024-the-resp-provider-keeps-each-keyspace-in-one-cluster-slot-with-its-revision-beside-it.md),
  [ADR-1025](1025-resp-notifications-and-watches-are-numbered-in-the-writing-script-published-over-pubsub-and-resync-on-any-doubt.md),
  [ADR-1027](1027-resp-records-live-in-one-table-per-keyspace-indexed-by-digests-of-their-segments.md),
  [ADR-1028](1028-resp-ownership-state-lives-in-fixed-keys-per-keyspace-bound-to-sessions-through-one-index.md),
  [ADR-1029](1029-resp-watches-read-each-written-record-from-the-table-and-membership-events-name-their-group.md),
  [ADR-1032](1032-the-postgresql-provider-runs-each-operation-as-one-statement-or-one-short-transaction-of-constant-sql.md),
  [ADR-1034](1034-postgresql-notifications-and-watches-are-numbered-in-the-writing-transaction-kept-in-a-bounded-log-and-woken-by-notify.md)
  and
  [ADR-1040](1040-the-consul-provider-runs-each-operation-as-one-request-one-transaction-or-a-bounded-loop-of-a-read-and-a-check-and-set.md).
- Design [D42](../designs/coordination.md#d42-benchmarks).
- Martin Kleppmann, "Designing Data-Intensive Applications", O'Reilly, 2017, chapter 1: percentiles, and load
  generation that keeps sending while earlier requests wait.
