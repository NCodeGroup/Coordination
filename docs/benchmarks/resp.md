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
| valkey | occurrence | 21,192 | 1.02 | 3.01 | 6.68 | 31.73 | 0 | - | - |
| valkey | record-swap | 8,954 | 2.62 | 6.86 | 18.96 | 39.14 | 0 | - | - |
| valkey | record-swap-spread | 10,043 | 2.12 | 6.66 | 14.41 | 37.01 | 0 | - | - |
| valkey | counter | 16,458 | 1.36 | 3.73 | 9.18 | 34.48 | 0 | - | - |
| valkey | lease | 5,388 | 5.05 | 10.40 | 19.89 | 39.67 | 0 | - | - |
| valkey | notification | 27,954 | 0.88 | 1.89 | 4.84 | 30.28 | 0 | 255,087 of 320,471 | 2 |
| valkey | record-watch | 8,122 | 2.93 | 7.57 | 20.10 | 41.41 | 0 | 0 of 106,655 | 5 |
| garnet | occurrence | 16,937 | 1.35 | 3.65 | 8.19 | 39.46 | 0 | - | - |
| garnet | record-swap | 9,579 | 2.65 | 6.13 | 13.34 | 39.53 | 0 | - | - |
| garnet | record-swap-spread | 11,199 | 2.08 | 5.45 | 12.60 | 36.36 | 0 | - | - |
| garnet | counter | 19,215 | 1.17 | 3.21 | 7.03 | 22.12 | 0 | - | - |
| garnet | lease | 5,668 | 4.73 | 10.06 | 18.08 | 39.42 | 0 | - | - |
| garnet | notification | 17,131 | 1.39 | 3.27 | 7.03 | 67.33 | 0 | 181,290 of 211,525 | 2 |
| garnet | record-watch | 6,099 | 4.29 | 9.31 | 22.81 | 50.86 | 0 | 33 of 73,734 | 3 |

### Subscribers with one caller

The two workloads that have a subscriber, run with one caller:
`dotnet run -c Release --project benchmarks/NCode.Coordination.Resp.Benchmarks -- --workload notification --workload record-watch --concurrency 1 --output artifacts/benchmarks/resp-subscribers.md`.

Concurrency 1, warm-up 2 s and 10 s measured per workload.

| Server | Workload | Ops/s | p50 (ms) | p90 (ms) | p99 (ms) | Max (ms) | Errors | Delivered | Resyncs |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| valkey | notification | 1,613 | 0.61 | 0.66 | 0.75 | 6.27 | 0 | 18,024 of 19,234 | 2 |
| valkey | record-watch | 1,414 | 0.69 | 0.77 | 0.93 | 6.56 | 0 | 2,840 of 16,940 | 2 |
| garnet | notification | 1,484 | 0.66 | 0.73 | 0.84 | 7.43 | 0 | 17,035 of 17,956 | 2 |
| garnet | record-watch | 1,347 | 0.72 | 0.83 | 1.26 | 7.38 | 0 | 1,432 of 16,076 | 2 |

## Reading

- **One keyspace's load ([ADR-1024](../decisions/1024-the-resp-provider-keeps-each-keyspace-in-one-cluster-slot-with-its-revision-beside-it.md)).**
  With 32 callers in one keyspace, `record-swap` runs at 8,954 operations a second on Valkey and 9,579 on Garnet;
  `record-swap-spread`, with a keyspace per caller, runs at 10,043 and 11,199, and its p99 is 14.41 ms against 18.96 ms
  on Valkey and 12.60 ms against 13.34 ms on Garnet. A consumer whose load on one keyspace nears the first figure
  spreads it across keyspaces.
- **Resyncs under load ([ADR-1025](../decisions/1025-resp-notifications-and-watches-are-numbered-in-the-writing-script-published-over-pubsub-and-resync-on-any-doubt.md)).**
  One caller publishing about 1,500 to 1,600 messages a second has 18,024 of 19,234 delivered on Valkey and 17,035 of
  17,956 on Garnet, with 2 resyncs on each. With 32 callers, at 27,954 and 17,131 messages a second, the subscriber has
  255,087 of 320,471 delivered on Valkey and 181,290 of 211,525 on Garnet, again with 2 resyncs on each. The subscriber
  falls behind the publishes, and the check that reads the topic's number every 5 seconds, with a second's grace,
  resyncs it, which is what loses the messages not delivered. A topic published to faster than one subscriber reads
  resyncs at about each check, a rate far above a settings topic's.
- **A watch's deliveries ([ADR-1029](../decisions/1029-resp-watches-read-each-written-record-from-the-table-and-membership-events-name-their-group.md)).**
  The watch delivers a write only when the record it reads still holds that write's revision, so a key written again
  before the watch reads it goes undelivered until its writes pause. With one caller, which writes one key, 2,840 of
  16,940 writes are delivered on Valkey and 1,432 of 16,076 on Garnet, with 2 resyncs on each. With 32 callers, 0 of
  106,655 are delivered on Valkey, with 5 resyncs, and 33 of 73,734 on Garnet, with 3. A watched view stays stale for
  as long as a key keeps changing faster than the watch reads it, which the watch needs a change to fix; this benchmark
  is rerun after it.
- **A keyspace's growth ([ADR-1027](../decisions/1027-resp-records-live-in-one-table-per-keyspace-indexed-by-digests-of-their-segments.md) and [ADR-1028](../decisions/1028-resp-ownership-state-lives-in-fixed-keys-per-keyspace-bound-to-sessions-through-one-index.md)).**
  Each run holds one record or session per caller, at most 32, so these numbers don't speak to a keyspace grown past
  what a script reads in bounded time.
