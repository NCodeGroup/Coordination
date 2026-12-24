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
| counter | Increments one counter that every caller shares | A rate limit's hot counter on one node, each increment a read and a check-and-set that contend, [ADR-1064](../decisions/1064-the-consul-providers-counters-sequences-and-topics-share-a-transaction-per-provider-and-providers-that-contend-take-turns.md) |
| counter-hosts | Increments one counter that every caller shares, the callers spread over 4 hosts, each with a provider of its own | A rate limit's hot counter on a cluster, whose nodes contend for one key |
| lease | Acquires and releases a lease bound to the caller's own session, all sessions in one keyspace | The refresh lease, a grant's and a release's transactions on the lease's key |
| notification | Publishes to one topic that one subscriber reads | A settings change's path, each publish a read and a check-and-set of the topic's key that the subscription's blocking reads see, [ADR-1043](../decisions/1043-consul-notifications-keep-a-topics-recent-messages-in-its-key-and-watches-diff-blocking-reads.md) |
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
| consul-21 | occurrence | 13,736 | 2.00 | 2.82 | 9.93 | 23.29 | 0 | - | - |
| consul-21 | record-swap | 14,796 | 1.77 | 3.03 | 9.59 | 26.35 | 0 | - | - |
| consul-21 | record-swap-spread | 14,459 | 1.80 | 3.08 | 9.91 | 26.66 | 0 | - | - |
| consul-21 | counter | 1,062 | 0.68 | 33.99 | 320.33 | 623.76 | 346 | - | - |
| consul-21 | counter-hosts | 1,381 | 0.51 | 23.05 | 289.64 | 604.41 | 316 | - | - |
| consul-21 | lease | 4,198 | 5.98 | 13.03 | 28.10 | 56.30 | 0 | - | - |
| consul-21 | notification | 792 | 0.99 | 51.83 | 353.09 | 553.73 | 372 | 3 of 9,205 | 49 |
| consul-21 | record-watch | 11,710 | 2.21 | 3.79 | 12.91 | 31.67 | 0 | 1,574 of 130,220 | 0 |
| consul-21 | record-watch-spread | 13,911 | 1.84 | 3.33 | 10.88 | 24.32 | 0 | 1,603 of 166,511 | 0 |
| consul-21 | set-add | 6,852 | 3.93 | 5.74 | 18.37 | 50.57 | 0 | - | - |
| consul-21 | set-add-hosts | 6,995 | 3.84 | 5.58 | 18.79 | 33.58 | 0 | - | - |
| consul-20 | occurrence | 14,406 | 1.92 | 2.55 | 9.77 | 30.56 | 0 | - | - |
| consul-20 | record-swap | 13,304 | 1.95 | 3.32 | 11.58 | 29.65 | 0 | - | - |
| consul-20 | record-swap-spread | 14,657 | 1.76 | 2.98 | 10.75 | 46.62 | 0 | - | - |
| consul-20 | counter | 2,341 | 0.43 | 8.05 | 243.13 | 563.91 | 312 | - | - |
| consul-20 | counter-hosts | 2,566 | 0.39 | 5.24 | 228.77 | 553.09 | 325 | - | - |
| consul-20 | lease | 7,103 | 3.76 | 5.47 | 18.58 | 34.41 | 0 | - | - |
| consul-20 | notification | 1,736 | 0.59 | 10.62 | 277.20 | 595.66 | 338 | 2 of 21,101 | 49 |
| consul-20 | record-watch | 14,139 | 1.81 | 3.22 | 10.56 | 32.42 | 0 | 1,570 of 168,140 | 0 |
| consul-20 | record-watch-spread | 14,054 | 1.77 | 3.48 | 11.11 | 41.90 | 0 | 1,597 of 169,333 | 0 |
| consul-20 | set-add | 7,406 | 3.59 | 5.53 | 17.51 | 30.59 | 0 | - | - |
| consul-20 | set-add-hosts | 7,096 | 3.77 | 5.60 | 18.60 | 40.81 | 0 | - | - |

### Eight callers on a counter

The workloads that increment a counter, with 8 callers:
`dotnet run -c Release --project benchmarks/NCode.Coordination.Consul.Benchmarks -- --workload counter --workload counter-hosts --concurrency 8 --output artifacts/benchmarks/consul-counter.md`.

Concurrency 8, warm-up 2 s and 10 s measured per workload.

| Server | Workload | Ops/s | p50 (ms) | p90 (ms) | p99 (ms) | Max (ms) | Errors | Delivered | Resyncs |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| consul-21 | counter | 2,689 | 0.37 | 0.60 | 52.39 | 550.84 | 29 | - | - |
| consul-21 | counter-hosts | 3,230 | 0.29 | 0.52 | 32.54 | 498.20 | 46 | - | - |
| consul-20 | counter | 3,528 | 0.25 | 0.50 | 32.44 | 530.54 | 43 | - | - |
| consul-20 | counter-hosts | 2,297 | 0.42 | 0.63 | 54.54 | 613.37 | 34 | - | - |

## Reading

- **A counter's writers ([ADR-1064](../decisions/1064-the-consul-providers-counters-sequences-and-topics-share-a-transaction-per-provider-and-providers-that-contend-take-turns.md)).**
  With 32 callers on one counter, `counter` fails 346 increments in 10 seconds on Consul 2.1 and 312 on Consul 2.0,
  and `counter-hosts`, spread over 4 hosts, 316 and 325, each as `unavailable` after the last of its 8 attempts, and
  the slowest increment takes 550 ms to 625 ms. With 8 callers, 29 to 46 fail. Each increment reads the counter, then
  writes it in a transaction that holds only while no other writer changed it, so the callers of one counter contend
  for its key as the etcd provider's did before
  [ADR-1060](../decisions/1060-the-calls-of-one-etcd-provider-that-add-to-a-counter-or-a-sequence-share-a-transaction-and-providers-that-contend-take-turns.md);
  ADR-1064 gives Consul the same shared transactions and turns.
- **A topic's publishers.** `notification`'s 32 publishers contend for the topic's key the same way and fail 372 and
  338 publishes. The subscriber receives 3 of 9,205 and 2 of 21,101 messages and resyncs 49 times, about every 250 ms:
  its blocking reads are paced to one each 250 ms when the key churns, and a topic keeps only its last 16 messages, so
  the subscriber falls more than 16 behind between reads and resyncs, as
  [ADR-1043](../decisions/1043-consul-notifications-keep-a-topics-recent-messages-in-its-key-and-watches-diff-blocking-reads.md)
  has it.
- **Watches ([ADR-1059](../decisions/1059-the-watches-of-one-consul-key-or-prefix-share-one-loop-of-blocking-reads.md)).**
  A record watch delivers what each answer of its blocking reads changed, and a watch that reads slowly takes the
  latest answer, so `record-watch` delivers about 1,600 of the 130,000 to 170,000 changes written, with no resync.
- **A set's adds.** 32 callers that add members of their own to one set fail no add, on one host or on four.
