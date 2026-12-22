# etcd provider benchmark

This document records the etcd provider's throughput and latency under concurrent load on etcd 3.7 and 3.5, measured
by `benchmarks/NCode.Coordination.Etcd.Benchmarks` as
[ADR-1044](../decisions/1044-a-providers-benchmark-is-a-load-harness-of-its-own-run-on-demand-against-servers-in-docker.md)
and
[ADR-1053](../decisions/1053-provider-benchmarks-share-one-harness-and-each-providers-benchmark-describes-only-its-servers.md)
describe. The numbers describe one machine and compare only with runs on it.

## How to run it

With Docker running, from the repository root:

```powershell
dotnet run -c Release --project benchmarks/NCode.Coordination.Etcd.Benchmarks -- --output artifacts/benchmarks/etcd.md
```

The benchmark starts a single etcd 3.7 member and then a single etcd 3.5 member in Docker, runs every workload against
each, and writes its report to the console and to the file `--output` names. `-- --help` lists the options: the number
of concurrent callers, the warm-up and the measured window, the workloads and servers to run, and the URLs of members
that already run.

## Workloads

Each workload runs in keyspaces created for the run, one that every caller shares or one for each caller, as its row
says, and every record, occurrence and counter it writes expires soon after the run ends.

| Workload | Each operation | What it measures |
| --- | --- | --- |
| occurrence | Records a new occurrence | The replay guard's hot path, one transaction that creates the occurrence's key |
| record-swap | Swaps the caller's own record against its last revision, all callers in one keyspace | A keyspace's writes per second, each one conditional transaction on the record's key |
| record-swap-spread | The same swap, each caller in a keyspace of its own | The same writes spread across keyspaces |
| counter | Increments one counter that every caller shares | A rate limit's hot counter, a read and a conditional transaction whose writers contend, the measure of [ADR-1048](../decisions/1048-the-etcd-provider-runs-each-operation-as-one-request-or-a-bounded-loop-of-a-read-and-a-conditional-transaction.md) |
| lease | Acquires and releases a lease bound to the caller's own session, all sessions in one keyspace | The refresh lease, a grant's and a release's transactions on the lease's key |
| notification | Publishes to one topic that one subscriber reads | A settings change's path, each publish one put of the topic's key that the subscription's watch reads, [ADR-1051](../decisions/1051-etcd-notifications-are-numbered-by-their-topic-keys-version-and-watches-resume-from-the-last-revision-delivered.md) |
| record-watch | Swaps the caller's own record under a prefix that one watcher reads | A watch's cost in one keyspace, each change read from the prefix's watch stream |
| record-watch-spread | Swaps the caller's own record in a keyspace of its own, each keyspace with one watcher | The changes per second etcd sustains with a watch stream per keyspace, [ADR-1056](../decisions/1056-the-watches-of-one-etcd-key-or-prefix-share-one-stream-while-it-hasnt-passed-their-revision.md) |

## Results

Run on 2026-12-22 on 12th Gen Intel(R) Core(TM) i7-12700H with 20 logical processors, Ubuntu 26.04.1 LTS with the Linux
kernel 7.0.0-48-generic, and Docker engine 29.10.2 with 20 CPUs and 30.6 GiB of memory, against the images
`quay.io/coreos/etcd:v3.7.4` and `quay.io/coreos/etcd:v3.5.36`, from a Release build. Each member keeps its data
directory in memory, so a commit's fsync writes no disk; on a member whose data is on disk, each commit also waits for
its fsync.

Concurrency 32, warm-up 2 s and 10 s measured per workload.

| Server | Workload | Ops/s | p50 (ms) | p90 (ms) | p99 (ms) | Max (ms) | Errors | Delivered | Resyncs |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| etcd-37 | occurrence | 19,266 | 1.47 | 2.41 | 4.98 | 10.26 | 0 | - | - |
| etcd-37 | record-swap | 18,591 | 1.47 | 2.50 | 6.56 | 15.51 | 0 | - | - |
| etcd-37 | record-swap-spread | 19,823 | 1.39 | 2.34 | 5.69 | 14.16 | 0 | - | - |
| etcd-37 | counter | 1,360 | 0.79 | 24.18 | 313.65 | 601.08 | 311 | - | - |
| etcd-37 | lease | 6,694 | 4.15 | 6.54 | 13.87 | 22.70 | 0 | - | - |
| etcd-37 | notification | 10,900 | 2.32 | 3.00 | 33.44 | 49.75 | 0 | 144,105 of 144,105 | 0 |
| etcd-37 | record-watch | 13,963 | 1.82 | 3.89 | 8.05 | 17.04 | 0 | 167,847 of 167,847 | 0 |
| etcd-37 | record-watch-spread | 13,266 | 1.97 | 3.96 | 8.36 | 16.04 | 0 | 158,994 of 158,994 | 0 |
| etcd-35 | occurrence | 22,501 | 1.27 | 2.01 | 4.18 | 10.70 | 0 | - | - |
| etcd-35 | record-swap | 20,217 | 1.36 | 2.30 | 5.55 | 20.28 | 0 | - | - |
| etcd-35 | record-swap-spread | 20,386 | 1.34 | 2.28 | 5.42 | 18.64 | 0 | - | - |
| etcd-35 | counter | 1,304 | 0.82 | 25.38 | 300.03 | 556.74 | 335 | - | - |
| etcd-35 | lease | 6,058 | 4.05 | 9.03 | 19.76 | 35.82 | 0 | - | - |
| etcd-35 | notification | 9,980 | 2.22 | 6.55 | 14.36 | 30.15 | 0 | 118,362 of 118,362 | 0 |
| etcd-35 | record-watch | 8,509 | 2.46 | 7.73 | 14.13 | 23.64 | 0 | 102,424 of 102,424 | 0 |
| etcd-35 | record-watch-spread | 8,349 | 2.54 | 7.62 | 14.80 | 20.91 | 0 | 100,339 of 100,339 | 0 |

### One caller

The workloads that hold one keyspace or one counter, or have a subscriber, run with one caller:
`dotnet run -c Release --project benchmarks/NCode.Coordination.Etcd.Benchmarks -- --workload record-swap --workload counter --workload notification --workload record-watch --concurrency 1 --output artifacts/benchmarks/etcd-one-caller.md`.

Concurrency 1, warm-up 2 s and 10 s measured per workload.

| Server | Workload | Ops/s | p50 (ms) | p90 (ms) | p99 (ms) | Max (ms) | Errors | Delivered | Resyncs |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| etcd-37 | record-swap | 2,634 | 0.38 | 0.47 | 0.75 | 4.19 | 0 | - | - |
| etcd-37 | counter | 1,378 | 0.72 | 0.90 | 1.33 | 2.03 | 0 | - | - |
| etcd-37 | notification | 2,720 | 0.36 | 0.43 | 0.70 | 3.86 | 0 | 32,542 of 32,542 | 0 |
| etcd-37 | record-watch | 2,418 | 0.42 | 0.49 | 0.79 | 2.20 | 0 | 29,124 of 29,124 | 0 |
| etcd-35 | record-swap | 3,059 | 0.32 | 0.41 | 0.67 | 1.45 | 0 | - | - |
| etcd-35 | counter | 1,547 | 0.66 | 0.82 | 1.16 | 1.98 | 0 | - | - |
| etcd-35 | notification | 3,026 | 0.34 | 0.39 | 0.50 | 1.78 | 0 | 36,231 of 36,231 | 0 |
| etcd-35 | record-watch | 2,411 | 0.41 | 0.48 | 0.76 | 2.06 | 0 | 28,971 of 28,971 | 0 |

## Reading

- **A counter's writers ([ADR-1048](../decisions/1048-the-etcd-provider-runs-each-operation-as-one-request-or-a-bounded-loop-of-a-read-and-a-conditional-transaction.md)).**
  With 32 callers on one counter, `counter` completes 1,360 increments a second on etcd 3.7 and 1,304 on etcd 3.5, and
  311 and 335 increments fail as `unavailable` once each of their attempts met another writer's change. With one
  caller, an increment takes 0.72 ms at the median on etcd 3.7 and 0.66 ms on etcd 3.5, 1,378 and 1,547 increments a
  second. An increment is a read and a conditional transaction, so one counter's writers contend and its increments a
  second stay near what one caller sustains, as ADR-1048 expects. At this load contention exhausts the attempts of some
  increments, the condition under which ADR-1048 says a record that weighs a lock per key supersedes it.
- **Shared watch streams ([ADR-1051](../decisions/1051-etcd-notifications-are-numbered-by-their-topic-keys-version-and-watches-resume-from-the-last-revision-delivered.md) and [ADR-1056](../decisions/1056-the-watches-of-one-etcd-key-or-prefix-share-one-stream-while-it-hasnt-passed-their-revision.md)).**
  With 32 callers, one topic's subscriber receives 144,105 of 144,105 and 118,362 of 118,362 of the messages published
  at 10,900 and 9,980 a second on etcd 3.7 and 3.5, and one prefix's watcher 167,847 of 167,847 and 102,424 of 102,424
  of the changes written at 13,963 and 8,509 a second, with no resync on either member. With a keyspace and a watcher
  per caller, `record-watch-spread` writes 13,266 changes a second on etcd 3.7 and 8,349 on etcd 3.5 with 32 watch
  streams open, 67% and 41% of the 19,823 and 20,386 that `record-swap-spread` writes with none.
- **etcd's history ([ADR-1051](../decisions/1051-etcd-notifications-are-numbered-by-their-topic-keys-version-and-watches-resume-from-the-last-revision-delivered.md) rule 11).**
  Each run holds one record or session per caller, at most 32, and the provider never compacts etcd's history, so
  these numbers don't speak to a history near etcd's space quota or to a watch further behind than the history etcd
  keeps.
