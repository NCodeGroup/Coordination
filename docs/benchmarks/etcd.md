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
| counter | Increments one counter that every caller shares | A rate limit's hot counter on one node, whose waiting increments share a transaction, [ADR-1060](../decisions/1060-the-calls-of-one-etcd-provider-that-add-to-a-counter-or-a-sequence-share-a-transaction-and-providers-that-contend-take-turns.md) |
| counter-hosts | Increments one counter that every caller shares, the callers spread over 4 hosts, each with a provider of its own | A rate limit's hot counter on a cluster, whose nodes contend for one key and take turns, [ADR-1060](../decisions/1060-the-calls-of-one-etcd-provider-that-add-to-a-counter-or-a-sequence-share-a-transaction-and-providers-that-contend-take-turns.md) |
| lease | Acquires and releases a lease bound to the caller's own session, all sessions in one keyspace | The refresh lease, a grant's and a release's transactions on the lease's key |
| notification | Publishes to one topic that one subscriber reads | A settings change's path, each publish one put of the topic's key that the subscription's watch reads, [ADR-1051](../decisions/1051-etcd-notifications-are-numbered-by-their-topic-keys-version-and-watches-resume-from-the-last-revision-delivered.md) |
| record-watch | Swaps the caller's own record under a prefix that one watcher reads | A watch's cost in one keyspace, each change read from the prefix's watch stream |
| record-watch-spread | Swaps the caller's own record in a keyspace of its own, each keyspace with one watcher | The changes per second etcd sustains with a watch stream per keyspace, [ADR-1056](../decisions/1056-the-watches-of-one-etcd-key-or-prefix-share-one-stream-while-it-hasnt-passed-their-revision.md) |
| set-add | Adds the caller's own member to one set that every caller shares, again and again | A set of live nodes that each node announces itself in at each heartbeat, each add a count and a transaction that compares the creation of the set's members, [ADR-1063](../decisions/1063-an-etcd-sets-add-compares-only-the-creation-of-the-sets-members.md) |
| set-add-hosts | The same adds, the callers spread over 4 hosts, each with a provider of its own | The same set on a cluster |

## Results

Run on 2026-12-22 on 12th Gen Intel(R) Core(TM) i7-12700H with 20 logical processors, Ubuntu 26.04.1 LTS with the Linux
kernel 7.0.0-48-generic, and Docker engine 29.10.2 with 20 CPUs and 30.6 GiB of memory, against the images
`quay.io/coreos/etcd:v3.7.4` and `quay.io/coreos/etcd:v3.5.36`, from a Release build. Each member keeps its data
directory in memory, so a commit's fsync writes no disk; on a member whose data is on disk, each commit also waits for
its fsync.

The workloads that increment a counter ran on another machine, [below](#a-counters-writers), and those that add to a
set ran on 2026-12-24, [below](#a-sets-adds).

Concurrency 32, warm-up 2 s and 10 s measured per workload.

| Server | Workload | Ops/s | p50 (ms) | p90 (ms) | p99 (ms) | Max (ms) | Errors | Delivered | Resyncs |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| etcd-37 | occurrence | 19,266 | 1.47 | 2.41 | 4.98 | 10.26 | 0 | - | - |
| etcd-37 | record-swap | 18,591 | 1.47 | 2.50 | 6.56 | 15.51 | 0 | - | - |
| etcd-37 | record-swap-spread | 19,823 | 1.39 | 2.34 | 5.69 | 14.16 | 0 | - | - |
| etcd-37 | lease | 6,694 | 4.15 | 6.54 | 13.87 | 22.70 | 0 | - | - |
| etcd-37 | notification | 10,900 | 2.32 | 3.00 | 33.44 | 49.75 | 0 | 144,105 of 144,105 | 0 |
| etcd-37 | record-watch | 13,963 | 1.82 | 3.89 | 8.05 | 17.04 | 0 | 167,847 of 167,847 | 0 |
| etcd-37 | record-watch-spread | 13,266 | 1.97 | 3.96 | 8.36 | 16.04 | 0 | 158,994 of 158,994 | 0 |
| etcd-35 | occurrence | 22,501 | 1.27 | 2.01 | 4.18 | 10.70 | 0 | - | - |
| etcd-35 | record-swap | 20,217 | 1.36 | 2.30 | 5.55 | 20.28 | 0 | - | - |
| etcd-35 | record-swap-spread | 20,386 | 1.34 | 2.28 | 5.42 | 18.64 | 0 | - | - |
| etcd-35 | lease | 6,058 | 4.05 | 9.03 | 19.76 | 35.82 | 0 | - | - |
| etcd-35 | notification | 9,980 | 2.22 | 6.55 | 14.36 | 30.15 | 0 | 118,362 of 118,362 | 0 |
| etcd-35 | record-watch | 8,509 | 2.46 | 7.73 | 14.13 | 23.64 | 0 | 102,424 of 102,424 | 0 |
| etcd-35 | record-watch-spread | 8,349 | 2.54 | 7.62 | 14.80 | 20.91 | 0 | 100,339 of 100,339 | 0 |

### One caller

The workloads that hold one keyspace, or have a subscriber, run with one caller:
`dotnet run -c Release --project benchmarks/NCode.Coordination.Etcd.Benchmarks -- --workload record-swap --workload notification --workload record-watch --concurrency 1 --output artifacts/benchmarks/etcd-one-caller.md`.

Concurrency 1, warm-up 2 s and 10 s measured per workload.

| Server | Workload | Ops/s | p50 (ms) | p90 (ms) | p99 (ms) | Max (ms) | Errors | Delivered | Resyncs |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| etcd-37 | record-swap | 2,634 | 0.38 | 0.47 | 0.75 | 4.19 | 0 | - | - |
| etcd-37 | notification | 2,720 | 0.36 | 0.43 | 0.70 | 3.86 | 0 | 32,542 of 32,542 | 0 |
| etcd-37 | record-watch | 2,418 | 0.42 | 0.49 | 0.79 | 2.20 | 0 | 29,124 of 29,124 | 0 |
| etcd-35 | record-swap | 3,059 | 0.32 | 0.41 | 0.67 | 1.45 | 0 | - | - |
| etcd-35 | notification | 3,026 | 0.34 | 0.39 | 0.50 | 1.78 | 0 | 36,231 of 36,231 | 0 |
| etcd-35 | record-watch | 2,411 | 0.41 | 0.48 | 0.76 | 2.06 | 0 | 28,971 of 28,971 | 0 |

### A counter's writers

The workloads that increment a counter, with `record-swap`, which writes a key of each caller's own, beside them: run on
2026-12-23 on a virtual machine with an Intel(R) Xeon(R) processor at 2.10 GHz and 4 logical processors, Ubuntu 24.04.5
LTS with the Linux kernel 6.18.44, and Docker engine 29.10.1 with 4 CPUs and 15.7 GiB of memory, against the same
images. These rows compare only with each other:
`dotnet run -c Release --project benchmarks/NCode.Coordination.Etcd.Benchmarks -- --workload record-swap --workload counter --workload counter-hosts --output artifacts/benchmarks/etcd-counter.md`.

Concurrency 32, warm-up 2 s and 10 s measured per workload.

| Server | Workload | Ops/s | p50 (ms) | p90 (ms) | p99 (ms) | Max (ms) | Errors | Delivered | Resyncs |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| etcd-37 | record-swap | 8,263 | 3.45 | 6.24 | 10.46 | 21.01 | 0 | - | - |
| etcd-37 | counter | 19,565 | 1.55 | 1.97 | 2.90 | 10.97 | 0 | - | - |
| etcd-37 | counter-hosts | 4,494 | 1.64 | 29.05 | 67.99 | 129.18 | 0 | - | - |
| etcd-35 | record-swap | 8,171 | 3.57 | 6.11 | 10.32 | 21.93 | 0 | - | - |
| etcd-35 | counter | 20,602 | 1.50 | 1.83 | 2.32 | 12.44 | 0 | - | - |
| etcd-35 | counter-hosts | 4,340 | 1.71 | 31.23 | 68.18 | 124.92 | 0 | - | - |

The same with `--concurrency 1`, without `counter-hosts`, which needs a caller for each host:

| Server | Workload | Ops/s | p50 (ms) | p90 (ms) | p99 (ms) | Max (ms) | Errors | Delivered | Resyncs |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| etcd-37 | record-swap | 1,655 | 0.58 | 0.70 | 1.12 | 5.77 | 0 | - | - |
| etcd-37 | counter | 796 | 1.22 | 1.43 | 2.17 | 4.34 | 0 | - | - |
| etcd-35 | record-swap | 1,605 | 0.60 | 0.74 | 1.09 | 4.36 | 0 | - | - |
| etcd-35 | counter | 775 | 1.25 | 1.48 | 2.20 | 5.02 | 0 | - | - |

### A set's adds

The workloads that add to a set, on the same machine as the first table, on 2026-12-24:
`dotnet run -c Release --project benchmarks/NCode.Coordination.Etcd.Benchmarks -- --workload set-add --workload set-add-hosts --output artifacts/benchmarks/etcd-set.md`.
Each add compares the creation revisions of the set's members
([ADR-1063](../decisions/1063-an-etcd-sets-add-compares-only-the-creation-of-the-sets-members.md)).

Concurrency 32, warm-up 2 s and 10 s measured per workload.

| Server | Workload | Ops/s | p50 (ms) | p90 (ms) | p99 (ms) | Max (ms) | Errors | Delivered | Resyncs |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| etcd-37 | set-add | 8,402 | 3.27 | 5.49 | 12.76 | 22.77 | 0 | - | - |
| etcd-37 | set-add-hosts | 9,060 | 3.06 | 5.00 | 11.66 | 22.72 | 0 | - | - |
| etcd-35 | set-add | 9,699 | 2.89 | 4.65 | 10.42 | 21.57 | 0 | - | - |
| etcd-35 | set-add-hosts | 10,091 | 2.80 | 4.38 | 9.88 | 22.54 | 0 | - | - |

The same workloads on etcd 3.7, with the `counter` workload beside them, when each add compared the modification
revisions of the set's members, as
[ADR-1048](../decisions/1048-the-etcd-provider-runs-each-operation-as-one-request-or-a-bounded-loop-of-a-read-and-a-conditional-transaction.md)
rule 9 had it:

Concurrency 32, warm-up 2 s and 10 s measured per workload.

| Server | Workload | Ops/s | p50 (ms) | p90 (ms) | p99 (ms) | Max (ms) | Errors | Delivered | Resyncs |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| etcd-37 | counter | 33,240 | 0.94 | 1.15 | 1.68 | 4.48 | 0 | - | - |
| etcd-37 | set-add | 8,364 | 2.28 | 3.49 | 4.78 | 532.42 | 284 | - | - |
| etcd-37 | set-add-hosts | 8,353 | 2.07 | 3.18 | 4.47 | 344.99 | 334 | - | - |

### Watch streams beside the writes

`record-swap` ran with 32 callers against members started as the benchmark starts them and given to it by `--etcd-37`
and `--etcd-35`, while other clients held watch streams open and read each change as it arrived: `curl` 8.18.0 on etcd's
JSON gateway, with or without `prev_kv`, each change's previous value, and `progress_notify`, which the provider's
watches ask for, and `etcdctl watch --prefix --prev-kv` on etcd's gRPC API. Each stream watches every key under the
provider's prefix, from `ncode-coordination/` up to `ncode-coordination0`, or a key of its own that no one writes.
`record-watch`, which reads the changes with the provider's own watch of one prefix, ran on the same members, and each
row's share is of the `record-swap` row beside no stream on its member. One stream on the gateway with `prev_kv`, beside
the etcd 3.5 member at `http://127.0.0.1:23579/`:

```shell
curl -sN -X POST http://127.0.0.1:23579/v3/watch -d '{"create_request":{"key":"bmNvZGUtY29vcmRpbmF0aW9uLw==","range_end":"bmNvZGUtY29vcmRpbmF0aW9uMA==","prev_kv":true,"progress_notify":true}}' > /dev/null
```

Concurrency 32, warm-up 2 s and 10 s measured per workload.

| Server | Workload | Watch streams beside it | Ops/s | % of none |
| --- | --- | --- | ---: | ---: |
| etcd-37 | record-swap | none | 20,045 | 100 |
| etcd-37 | record-swap | one on the gateway | 18,528 | 92 |
| etcd-37 | record-swap | one on the gateway with `prev_kv` | 15,105 | 75 |
| etcd-37 | record-swap | one on gRPC with `--prev-kv` | 14,794 | 74 |
| etcd-37 | record-swap | four on the gateway with `prev_kv` | 11,190 | 56 |
| etcd-37 | record-swap | 32 of unwritten keys on the gateway with `prev_kv` | 21,846 | 109 |
| etcd-37 | record-watch | the provider's own | 14,909 | 74 |
| etcd-35 | record-swap | none | 21,908 | 100 |
| etcd-35 | record-swap | one on the gateway | 19,771 | 90 |
| etcd-35 | record-swap | one on the gateway with `prev_kv` | 12,082 | 55 |
| etcd-35 | record-swap | one on gRPC with `--prev-kv` | 12,032 | 55 |
| etcd-35 | record-swap | four on the gateway with `prev_kv` | 7,660 | 35 |
| etcd-35 | record-swap | 32 of unwritten keys on the gateway with `prev_kv` | 22,635 | 103 |
| etcd-35 | record-watch | the provider's own | 12,024 | 55 |

## Reading

- **A counter's writers ([ADR-1060](../decisions/1060-the-calls-of-one-etcd-provider-that-add-to-a-counter-or-a-sequence-share-a-transaction-and-providers-that-contend-take-turns.md)).**
  With 32 callers on one counter, `counter` completes 19,565 increments a second on etcd 3.7 and 20,602 on etcd 3.5,
  where one caller completes 796 and 775, since the increments that wait for the counter share its next transaction.
  Spread over 4 hosts, the same callers complete 4,494 and 4,340 a second, as the hosts' transactions take turns, and
  the longest increment takes 129 ms and 125 ms. No increment fails.
- **A set's adds ([ADR-1063](../decisions/1063-an-etcd-sets-add-compares-only-the-creation-of-the-sets-members.md)).**
  With 32 callers that add members of their own to one set, `set-add` completes 8,402 adds a second on etcd 3.7 and
  9,699 on etcd 3.5, and `set-add-hosts`, spread over 4 hosts, 9,060 and 10,091, with no failure and the slowest add
  under 23 ms. When each add compared the modification revisions of the set's members, 284 and 334 of the adds failed
  on etcd 3.7 and the slowest took 532 ms: each add of a member that is present replaced it, which failed the compare
  of every new member's add, so the new members starved.
- **Shared watch streams ([ADR-1051](../decisions/1051-etcd-notifications-are-numbered-by-their-topic-keys-version-and-watches-resume-from-the-last-revision-delivered.md) and [ADR-1056](../decisions/1056-the-watches-of-one-etcd-key-or-prefix-share-one-stream-while-it-hasnt-passed-their-revision.md)).**
  With 32 callers, one topic's subscriber receives 144,105 of 144,105 and 118,362 of 118,362 of the messages published
  at 10,900 and 9,980 a second on etcd 3.7 and 3.5, and one prefix's watcher 167,847 of 167,847 and 102,424 of 102,424
  of the changes written at 13,963 and 8,509 a second, with no resync on either member. With a keyspace and a watcher
  per caller, `record-watch-spread` writes 13,266 changes a second on etcd 3.7 and 8,349 on etcd 3.5 with 32 watch
  streams open, 67% and 41% of the 19,823 and 20,386 that `record-swap-spread` writes with none.
- **Watch streams beside the writes ([ADR-1051](../decisions/1051-etcd-notifications-are-numbered-by-their-topic-keys-version-and-watches-resume-from-the-last-revision-delivered.md)).**
  A watch stream that asks for each change's previous value costs the writes it delivers in etcd itself, not in the
  provider's requests or etcd's JSON gateway: one such stream that a plain client holds leaves `record-swap` 12,082
  writes a second on etcd 3.5 on the gateway and 12,032 on gRPC, 55% of the 21,908 it writes beside none, and 15,105 and
  14,794 on etcd 3.7, 75% and 74% of 20,045, as the provider's own watch leaves `record-watch` 12,024 and 14,909, while
  a stream without previous values leaves 19,771 and 18,528, 90% and 92%. The cost follows the changes the streams
  deliver, not the number of streams open: four streams of every change leave 7,660 and 11,190, 35% and 56%, and 32
  streams of keys that no one writes leave 22,635 and 21,846. The run doesn't show why etcd 3.5 serves a change's
  previous value at a higher cost than etcd 3.7.
- **etcd's history ([ADR-1051](../decisions/1051-etcd-notifications-are-numbered-by-their-topic-keys-version-and-watches-resume-from-the-last-revision-delivered.md) rule 11).**
  Each run holds one record or session per caller, at most 32, and the provider never compacts etcd's history, so
  these numbers don't speak to a history near etcd's space quota or to a watch further behind than the history etcd
  keeps.
