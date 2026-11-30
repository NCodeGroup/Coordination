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

Each workload runs in keyspaces created for the run, one that every caller shares or one for each caller, as its row
says, and every record, occurrence and counter it writes expires soon after the run ends.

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
| valkey | occurrence | 56,621 | 0.55 | 0.62 | 0.77 | 28.35 | 0 | - | - |
| valkey | record-swap | 26,045 | 1.21 | 1.55 | 2.04 | 29.90 | 0 | - | - |
| valkey | record-swap-spread | 27,078 | 1.17 | 1.50 | 1.91 | 42.68 | 0 | - | - |
| valkey | counter | 50,756 | 0.61 | 0.73 | 0.90 | 28.23 | 0 | - | - |
| valkey | lease | 13,696 | 2.38 | 2.82 | 3.57 | 27.09 | 0 | - | - |
| valkey | notification | 47,796 | 0.66 | 0.76 | 0.93 | 42.74 | 0 | 573,328 of 573,328 | 0 |
| valkey | record-watch | 24,847 | 1.22 | 1.61 | 2.64 | 30.94 | 0 | 142,927 of 301,329 | 0 |
| garnet | occurrence | 53,700 | 0.58 | 0.64 | 0.75 | 29.20 | 0 | - | - |
| garnet | record-swap | 25,943 | 1.32 | 1.49 | 1.99 | 31.30 | 0 | - | - |
| garnet | record-swap-spread | 25,706 | 1.33 | 1.50 | 1.98 | 36.02 | 0 | - | - |
| garnet | counter | 47,017 | 0.66 | 0.75 | 0.86 | 30.77 | 0 | - | - |
| garnet | lease | 13,232 | 2.57 | 2.84 | 3.56 | 29.86 | 0 | - | - |
| garnet | notification | 38,973 | 0.81 | 0.91 | 1.08 | 25.33 | 0 | 467,734 of 467,734 | 0 |
| garnet | record-watch | 17,165 | 1.84 | 2.36 | 3.17 | 30.10 | 0 | 105,365 of 205,914 | 0 |

### Subscribers with one caller

The two workloads that have a subscriber, run with one caller:
`dotnet run -c Release --project benchmarks/NCode.Coordination.Resp.Benchmarks -- --workload notification --workload record-watch --concurrency 1 --output artifacts/benchmarks/resp-subscribers.md`.

Concurrency 1, warm-up 2 s and 10 s measured per workload.

| Server | Workload | Ops/s | p50 (ms) | p90 (ms) | p99 (ms) | Max (ms) | Errors | Delivered | Resyncs |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| valkey | notification | 1,801 | 0.55 | 0.59 | 0.65 | 3.32 | 0 | 21,495 of 21,495 | 0 |
| valkey | record-watch | 1,602 | 0.62 | 0.67 | 0.73 | 4.01 | 0 | 10,036 of 19,203 | 0 |
| garnet | notification | 1,625 | 0.61 | 0.65 | 0.71 | 4.47 | 0 | 19,448 of 19,448 | 0 |
| garnet | record-watch | 1,528 | 0.65 | 0.70 | 0.78 | 3.96 | 0 | 11,444 of 18,244 | 0 |

## Reading

- **One keyspace's load ([ADR-1024](../decisions/1024-the-resp-provider-keeps-each-keyspace-in-one-cluster-slot-with-its-revision-beside-it.md)).**
  With 32 callers in one keyspace, `record-swap` runs at 26,045 operations a second on Valkey and 25,943 on Garnet;
  `record-swap-spread`, with a keyspace per caller, runs at 27,078 and 25,706, and its p99 is 1.91 ms against 2.04 ms
  on Valkey and 1.98 ms against 1.99 ms on Garnet. At this load one keyspace and a keyspace per caller run alike, so
  the load doesn't reach what one keyspace holds; a consumer whose load on one keyspace nears the first figure spreads
  it across keyspaces.
- **Resyncs under load ([ADR-1025](../decisions/1025-resp-notifications-and-watches-are-numbered-in-the-writing-script-published-over-pubsub-and-resync-on-any-doubt.md)).**
  One caller publishing about 1,800 messages a second on Valkey and 1,600 on Garnet has 21,495 of 21,495 delivered on
  Valkey and 19,448 of 19,448 on Garnet, with no resync on either. With 32 callers, at 47,796 and 38,973 messages a
  second, the subscriber has 573,328 of 573,328 delivered on Valkey and 467,734 of 467,734 on Garnet, again with no
  resync. A subscription goes on handling messages through a check's grace, so it resyncs only when the messages it
  is waiting for don't arrive within the grace.
- **A watch's deliveries ([ADR-1029](../decisions/1029-resp-watches-read-each-written-record-from-the-table-and-membership-events-name-their-group.md), [ADR-1045](../decisions/1045-a-resp-record-watch-keeps-a-record-it-reads-ahead-and-delivers-it-at-its-own-revision.md) and [ADR-1052](../decisions/1052-a-resp-record-watch-reads-the-records-of-the-events-queued-for-it-in-one-call.md)).**
  The watch keeps a record it reads at a later revision than an event's and delivers it at its revision, so a busy key
  reaches the subscriber once per read, not once per write, and it reads the records of the events queued for it in
  one call, so its reads keep pace with the keyspace's writes. With one caller, which writes one key, 10,036 of 19,203
  writes are delivered on Valkey and 11,444 of 18,244 on Garnet, with no resync. With 32 callers writing about 25,000
  records a second on Valkey and 17,000 on Garnet into one keyspace, 142,927 of 301,329 are delivered on Valkey, with
  0 resyncs, and 105,365 of 205,914 on Garnet, with 0.
- **A keyspace's growth ([ADR-1027](../decisions/1027-resp-records-live-in-one-table-per-keyspace-indexed-by-digests-of-their-segments.md) and [ADR-1028](../decisions/1028-resp-ownership-state-lives-in-fixed-keys-per-keyspace-bound-to-sessions-through-one-index.md)).**
  Each run holds one record or session per caller, at most 32, so these numbers don't speak to a keyspace grown past
  what a script reads in bounded time.
