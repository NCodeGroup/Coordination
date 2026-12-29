# Consul provider benchmark

This document records the Consul provider's throughput and latency under concurrent load on Consul 2.1 and 2.0,
measured by `benchmarks/NCode.Coordination.Consul.Benchmarks` as
[ADR-1044](../decisions/1044-a-providers-benchmark-is-a-load-harness-of-its-own-run-on-demand-against-servers-in-docker.md)
and
[ADR-1053](../decisions/1053-provider-benchmarks-share-one-harness-and-each-providers-benchmark-describes-only-its-servers.md)
describe. The numbers describe one machine and compare only with runs on it.

## How to run it

With Docker running, from the repository root:

```powershell
dotnet run -c Release --project benchmarks/NCode.Coordination.Consul.Benchmarks -- --output artifacts/benchmarks/consul.md
```

The benchmark starts a single Consul 2.1 server and then a single Consul 2.0 server in Docker, runs every workload
against each, and writes its report to the console and to the file `--output` names. `-- --help` lists the options:
the number of concurrent callers, the warm-up and the measured window, the workloads and servers to run, and the URLs of
servers that already run.

## Workloads

Each workload runs in keyspaces created for the run, one that every caller shares or one for each caller, as its row
says, and every record, occurrence, counter and member it writes expires soon after the run ends.

| Workload | Each operation | What it measures |
| --- | --- | --- |
| occurrence | Records a new occurrence | The replay guard's hot path, one transaction that creates the occurrence's key |
| record-swap | Swaps the caller's own record against its last revision, all callers in one keyspace | A keyspace's writes per second, each a read and a check-and-set of the record's key |
| record-swap-spread | The same swap, each caller in a keyspace of its own | The same writes spread across keyspaces |
| counter | Increments one counter that every caller shares | A rate limit's hot counter on one node, whose increments share the provider's transactions, [ADR-1064](../decisions/1064-the-consul-providers-counters-sequences-and-topics-share-a-transaction-per-provider-and-providers-that-contend-take-turns.md) |
| counter-hosts | Increments one counter that every caller shares, the callers spread over 4 hosts, each with a provider of its own | A rate limit's hot counter on a cluster, whose nodes contend for one key |
| lease | Acquires and releases a lease bound to the caller's own session, all sessions in one keyspace | The refresh lease, a grant's and a release's transactions on the lease's key |
| notification | Publishes to one topic that one subscriber reads | A settings change's path, the publishes sharing the provider's transactions on the topic's key, which the subscription's blocking reads see, [ADR-1043](../decisions/1043-consul-notifications-keep-a-topics-recent-messages-in-its-key-and-watches-diff-blocking-reads.md) |
| record-watch | Swaps the caller's own record under a prefix that one watcher reads | A watch's cost in one keyspace, each answer of the prefix's blocking reads diffed |
| record-watch-spread | Swaps the caller's own record in a keyspace of its own, each keyspace with one watcher | The changes per second Consul sustains with a loop of blocking reads per keyspace, [ADR-1059](../decisions/1059-the-watches-of-one-consul-key-or-prefix-share-one-loop-of-blocking-reads.md) |
| set-add | Adds the caller's own member to one set that every caller shares, again and again | A set of live nodes that each node announces itself in at each heartbeat |
| set-add-hosts | The same adds, the callers spread over 4 hosts, each with a provider of its own | The same set on a cluster |

## Results

Run on 2026-12-24 on 12th Gen Intel(R) Core(TM) i7-12700H with 20 logical processors, Ubuntu 26.04.1 LTS with the Linux
kernel 7.0.0-48-generic, and Docker engine 29.10.2 with 20 CPUs and 30.6 GiB of memory, against the images
`hashicorp/consul:2.1.1` and `hashicorp/consul:2.0.4`, from a Release build. Each server keeps its data directory in
memory and runs with `raft_multiplier` 1, so a commit writes no disk; on a server whose data is on disk, each commit
also waits for its write.

Concurrency 32, warm-up 2 s and 10 s measured per workload.

| Server | Workload | Ops/s | p50 (ms) | p90 (ms) | p99 (ms) | Max (ms) | Errors | Delivered | Resyncs |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| consul-21 | occurrence | 10,909 | 2.17 | 5.09 | 12.24 | 38.93 | 0 | - | - |
| consul-21 | record-swap | 4,515 | 6.47 | 11.44 | 23.41 | 65.13 | 0 | - | - |
| consul-21 | record-swap-spread | 5,841 | 4.40 | 9.45 | 20.84 | 54.63 | 0 | - | - |
| consul-21 | counter | 5,006 | 5.87 | 10.65 | 15.89 | 47.66 | 0 | - | - |
| consul-21 | counter-hosts | 3,069 | 1.41 | 36.20 | 93.88 | 208.50 | 0 | - | - |
| consul-21 | lease | 5,752 | 4.58 | 7.21 | 22.65 | 41.16 | 0 | - | - |
| consul-21 | notification | 21,032 | 1.47 | 1.83 | 3.09 | 19.21 | 0 | 32 of 251,744 | 49 |
| consul-21 | record-watch | 12,744 | 2.01 | 3.61 | 11.74 | 26.54 | 0 | 1,575 of 152,411 | 0 |
| consul-21 | record-watch-spread | 13,008 | 1.94 | 3.70 | 11.70 | 29.08 | 0 | 1,605 of 154,762 | 0 |
| consul-21 | set-add | 6,456 | 4.06 | 6.48 | 20.13 | 38.32 | 0 | - | - |
| consul-21 | set-add-hosts | 6,165 | 4.36 | 6.71 | 19.83 | 33.89 | 0 | - | - |
| consul-20 | occurrence | 15,288 | 1.85 | 2.40 | 8.50 | 23.04 | 0 | - | - |
| consul-20 | record-swap | 13,336 | 1.89 | 3.49 | 11.70 | 30.02 | 0 | - | - |
| consul-20 | record-swap-spread | 13,163 | 1.93 | 3.41 | 12.54 | 32.59 | 0 | - | - |
| consul-20 | counter | 26,865 | 1.15 | 1.48 | 2.70 | 34.41 | 0 | - | - |
| consul-20 | counter-hosts | 3,270 | 1.89 | 34.30 | 84.62 | 158.60 | 0 | - | - |
| consul-20 | lease | 2,088 | 14.28 | 21.80 | 46.57 | 83.62 | 0 | - | - |
| consul-20 | notification | 10,339 | 1.93 | 7.77 | 14.99 | 21.75 | 0 | 33 of 112,227 | 48 |
| consul-20 | record-watch | 4,180 | 6.78 | 11.77 | 26.88 | 57.82 | 0 | 1,570 of 51,377 | 0 |
| consul-20 | record-watch-spread | 3,831 | 7.61 | 12.32 | 23.67 | 47.54 | 0 | 1,605 of 46,127 | 0 |
| consul-20 | set-add | 2,080 | 14.15 | 20.61 | 42.38 | 94.87 | 0 | - | - |
| consul-20 | set-add-hosts | 3,232 | 8.44 | 14.75 | 36.22 | 75.61 | 0 | - | - |

### Eight callers on a counter

The workloads that increment a counter, with 8 callers:
`dotnet run -c Release --project benchmarks/NCode.Coordination.Consul.Benchmarks -- --workload counter --workload counter-hosts --concurrency 8 --output artifacts/benchmarks/consul-counter.md`.

Concurrency 8, warm-up 2 s and 10 s measured per workload.

| Server | Workload | Ops/s | p50 (ms) | p90 (ms) | p99 (ms) | Max (ms) | Errors | Delivered | Resyncs |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| consul-21 | counter | 10,367 | 0.73 | 1.07 | 1.59 | 4.93 | 0 | - | - |
| consul-21 | counter-hosts | 2,744 | 0.69 | 2.37 | 49.20 | 99.91 | 0 | - | - |
| consul-20 | counter | 10,958 | 0.68 | 1.02 | 1.61 | 2.81 | 0 | - | - |
| consul-20 | counter-hosts | 2,880 | 0.67 | 2.25 | 50.64 | 98.62 | 0 | - | - |

## Reading

- **A counter's writers ([ADR-1064](../decisions/1064-the-consul-providers-counters-sequences-and-topics-share-a-transaction-per-provider-and-providers-that-contend-take-turns.md)).**
  The increments of one provider share a transaction, and providers that contend for a counter take turns behind a
  session-locked key, as the etcd provider's do
  ([ADR-1060](../decisions/1060-the-calls-of-one-etcd-provider-that-add-to-a-counter-or-a-sequence-share-a-transaction-and-providers-that-contend-take-turns.md)).
  With 32 callers on one counter, `counter` fails no increment in 10 seconds, at 5,006 and 26,865 increments a second,
  and `counter-hosts`, spread over 4 hosts that take turns, fails none, at about 3,100 and 3,300 a second. With 8
  callers, no increment fails either.
- **A topic's publishers.** `notification`'s 32 publishers share transactions the same way and fail no publish, at
  21,032 and 10,339 a second. The subscriber receives 32 of 251,744 and 33 of 112,227 messages and resyncs 49 and 48
  times, about every 250 ms: its blocking reads are paced to one each 250 ms when the key churns, and a topic keeps only
  its last 16 messages, so the subscriber falls more than 16 behind between reads and resyncs, as
  [ADR-1043](../decisions/1043-consul-notifications-keep-a-topics-recent-messages-in-its-key-and-watches-diff-blocking-reads.md)
  has it.
- **Watches ([ADR-1059](../decisions/1059-the-watches-of-one-consul-key-or-prefix-share-one-loop-of-blocking-reads.md)).**
  A record watch delivers what each answer of its blocking reads changed, and a watch that reads slowly takes the
  latest answer, so `record-watch` delivers about 1,600 of the 46,000 to 155,000 changes written, with no resync.
- **A set's adds.** 32 callers that add members of their own to one set fail no add, on one host or on four.
