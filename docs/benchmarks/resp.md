# RESP provider benchmark

This document records the RESP provider's throughput and latency under concurrent load on Valkey and Garnet, measured
by `benchmarks/NCode.Coordination.Resp.Benchmarks` as
[ADR-1044](../decisions/1044-a-providers-benchmark-is-a-load-harness-of-its-own-run-on-demand-against-servers-in-docker.md)
describes. The numbers describe one machine and compare only with runs on it.

## How to run it

With Docker running, from the repository root:

```powershell
dotnet run -c Release --project benchmarks/NCode.Coordination.Resp.Benchmarks -- --output artifacts/benchmarks/resp.md
```

The benchmark starts Valkey and then Garnet in Docker, runs every workload against each, and writes its report to the
console and to the file `--output` names. `-- --help` lists the options: the number of concurrent callers, the warm-up
and the measured window, the workloads and servers to run, and the addresses of servers that already run.

## Workloads

Each workload runs in a keyspace of its own, created for the run, and every record, occurrence and counter it writes
expires soon after the run ends.

| Workload | Each operation | What it measures |
| --- | --- | --- |
| occurrence | Records a new occurrence | The replay guard's hot path, a proof's `jti` recorded once |
| record-swap | Swaps the caller's own record against its last revision, all callers in one keyspace | One keyspace's load, the measure of [ADR-1024](../decisions/1024-the-resp-provider-keeps-each-keyspace-in-one-cluster-slot-with-its-revision-beside-it.md) |
| record-swap-spread | The same swap, each caller in a keyspace of its own | The same work with the load spread across keyspaces |
| counter | Increments one counter that every caller shares | A rate limit's hot counter |
| lease | Acquires and releases a lease bound to the caller's own session, all sessions in one keyspace | The refresh lease, and the ownership state of [ADR-1028](../decisions/1028-resp-ownership-state-lives-in-fixed-keys-per-keyspace-bound-to-sessions-through-one-index.md) |
| notification | Publishes to one topic that one subscriber reads | A settings change's path, and the resyncs of [ADR-1025](../decisions/1025-resp-notifications-and-watches-are-numbered-in-the-writing-script-published-over-pubsub-and-resync-on-any-doubt.md) |
| record-watch | Swaps the caller's own record under a prefix that one watcher reads | A watch's cost, the measure of [ADR-1029](../decisions/1029-resp-watches-read-each-written-record-from-the-table-and-membership-events-name-their-group.md) |

## Results

Run on 2026-11-29 on an AMD Ryzen 7 9800X3D 8-Core Processor with 16 logical processors, Microsoft Windows 11 Pro
10.0.28000, and Docker Desktop's engine 29.8.2 with 16 CPUs and 15.2 GiB of memory, against the images
`valkey/valkey:9.2.0` and `ghcr.io/microsoft/garnet:2.2.13`, from a Release build.

Concurrency 32, warm-up 2 s and 10 s measured per workload.

| Server | Workload | Ops/s | p50 (ms) | p90 (ms) | p99 (ms) | Max (ms) | Errors | Delivered | Resyncs |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| valkey | occurrence | 53,859 | 0.58 | 0.65 | 0.82 | 31.61 | 0 | - | - |
| valkey | record-swap | 27,053 | 1.17 | 1.50 | 1.94 | 23.61 | 0 | - | - |
| valkey | record-swap-spread | 26,069 | 1.21 | 1.56 | 2.05 | 14.23 | 0 | - | - |
| valkey | counter | 49,589 | 0.62 | 0.74 | 1.00 | 25.59 | 0 | - | - |
| valkey | lease | 13,600 | 2.35 | 2.85 | 3.69 | 29.16 | 0 | - | - |
| valkey | notification | 47,462 | 0.66 | 0.77 | 1.00 | 27.72 | 0 | 569,034 of 569,034 | 0 |
| valkey | record-watch | 25,455 | 1.20 | 1.56 | 2.56 | 38.92 | 0 | 4,797 of 307,060 | 170 |
| garnet | occurrence | 52,663 | 0.59 | 0.65 | 0.80 | 28.00 | 0 | - | - |
| garnet | record-swap | 25,276 | 1.34 | 1.54 | 2.10 | 21.69 | 0 | - | - |
| garnet | record-swap-spread | 25,604 | 1.32 | 1.52 | 2.08 | 28.99 | 0 | - | - |
| garnet | counter | 46,612 | 0.67 | 0.75 | 0.91 | 45.98 | 0 | - | - |
| garnet | lease | 13,164 | 2.51 | 2.90 | 3.70 | 19.38 | 0 | - | - |
| garnet | notification | 37,952 | 0.83 | 0.94 | 1.19 | 28.94 | 0 | 456,820 of 456,820 | 0 |
| garnet | record-watch | 16,075 | 1.95 | 2.54 | 3.63 | 15.44 | 0 | 3,316 of 194,817 | 106 |

### Subscribers with one caller

The two workloads that have a subscriber, run with one caller:
`dotnet run -c Release --project benchmarks/NCode.Coordination.Resp.Benchmarks -- --workload notification --workload record-watch --concurrency 1 --output artifacts/benchmarks/resp-subscribers.md`.

Concurrency 1, warm-up 2 s and 10 s measured per workload.

| Server | Workload | Ops/s | p50 (ms) | p90 (ms) | p99 (ms) | Max (ms) | Errors | Delivered | Resyncs |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| valkey | notification | 1,641 | 0.56 | 0.62 | 1.75 | 13.13 | 0 | 19,859 of 19,859 | 0 |
| valkey | record-watch | 1,590 | 0.62 | 0.67 | 0.74 | 4.19 | 0 | 10,316 of 18,952 | 0 |
| garnet | notification | 1,613 | 0.61 | 0.66 | 0.72 | 4.32 | 0 | 19,276 of 19,276 | 0 |
| garnet | record-watch | 1,510 | 0.65 | 0.71 | 0.81 | 5.82 | 0 | 12,431 of 18,072 | 0 |

## Reading

- **One keyspace's load ([ADR-1024](../decisions/1024-the-resp-provider-keeps-each-keyspace-in-one-cluster-slot-with-its-revision-beside-it.md)).**
  With 32 callers in one keyspace, `record-swap` runs at 27,053 operations a second on Valkey and 25,276 on Garnet;
  `record-swap-spread`, with a keyspace per caller, runs at 26,069 and 25,604, and its p99 is 2.05 ms against 1.94 ms
  on Valkey and 2.08 ms against 2.10 ms on Garnet. At this load one keyspace and a keyspace per caller run alike, so
  the load doesn't reach what one keyspace holds; a consumer whose load on one keyspace nears the first figure spreads
  it across keyspaces.
- **Resyncs under load ([ADR-1025](../decisions/1025-resp-notifications-and-watches-are-numbered-in-the-writing-script-published-over-pubsub-and-resync-on-any-doubt.md)).**
  One caller publishing about 1,600 messages a second has 19,859 of 19,859 delivered on Valkey and 19,276 of 19,276 on
  Garnet, with no resync on either. With 32 callers, at 47,462 and 37,952 messages a second, the subscriber has
  569,034 of 569,034 delivered on Valkey and 456,820 of 456,820 on Garnet, again with no resync. A subscription goes
  on handling messages through a check's grace, so it resyncs only when the messages it is waiting for don't arrive
  within the grace.
- **A watch's deliveries ([ADR-1029](../decisions/1029-resp-watches-read-each-written-record-from-the-table-and-membership-events-name-their-group.md) and [ADR-1045](../decisions/1045-a-resp-record-watch-keeps-a-record-it-reads-ahead-and-delivers-it-at-its-own-revision.md)).**
  The watch keeps a record it reads at a later revision than an event's and delivers it at its revision, so a busy key
  reaches the subscriber once per read, not once per write. With one caller, which writes one key, 10,316 of 18,952
  writes are delivered on Valkey and 12,431 of 18,072 on Garnet, with no resync. With 32 callers, 4,797 of 307,060 are
  delivered on Valkey, with 170 resyncs, and 3,316 of 194,817 on Garnet, with 106. The watch reads each written record
  from the keyspace one at a time, so with 32 callers writing about 25,000 records a second on Valkey and 16,000 on
  Garnet into one keyspace its 1,024-signal feed fills and it resyncs, 170 times on Valkey and 106 on Garnet in the
  10-second window. That is ADR-1029's condition that resyncs from a full queue are common, met at this load:
  [#89](https://github.com/NCodeGroup/Coordination/issues/89) chooses between the designs that record names, values in
  each event or a larger queue, and reading the records of several queued events in one call.
- **A keyspace's growth ([ADR-1027](../decisions/1027-resp-records-live-in-one-table-per-keyspace-indexed-by-digests-of-their-segments.md) and [ADR-1028](../decisions/1028-resp-ownership-state-lives-in-fixed-keys-per-keyspace-bound-to-sessions-through-one-index.md)).**
  Each run holds one record or session per caller, at most 32, so these numbers don't speak to a keyspace grown past
  what a script reads in bounded time.
