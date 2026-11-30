# PostgreSQL provider benchmark

This document records the PostgreSQL provider's throughput and latency under concurrent load on PostgreSQL 19 and 15,
measured by `benchmarks/NCode.Coordination.PostgreSql.Benchmarks` as
[ADR-1044](../decisions/1044-a-providers-benchmark-is-a-load-harness-of-its-own-run-on-demand-against-servers-in-docker.md)
and
[ADR-1053](../decisions/1053-provider-benchmarks-share-one-harness-and-each-providers-benchmark-describes-only-its-servers.md)
describe. The numbers describe one machine and compare only with runs on it.

## How to run it

With Docker running, from the repository root:

```powershell
dotnet run -c Release --project benchmarks/NCode.Coordination.PostgreSql.Benchmarks -- --output artifacts/benchmarks/postgresql.md
```

The benchmark starts PostgreSQL 19 and then PostgreSQL 15 in Docker, runs every workload against each, and writes its
report to the console and to the file `--output` names. `-- --help` lists the options: the number of concurrent callers,
the warm-up and the measured window, the workloads and servers to run, and the connection strings of servers that
already run.

## Workloads

Each workload runs in keyspaces created for the run, one that every caller shares or one for each caller, as its row
says, and every record, occurrence and counter it writes expires soon after the run ends.

| Workload | Each operation | What it measures |
| --- | --- | --- |
| occurrence | Records a new occurrence | The replay guard's hot path, one statement that takes no keyspace's row |
| record-swap | Swaps the caller's own record against its last revision, all callers in one keyspace | A keyspace's watched writes per second, each holding its keyspace's row, the measure of [ADR-1032](../decisions/1032-the-postgresql-provider-runs-each-operation-as-one-statement-or-one-short-transaction-of-constant-sql.md) |
| record-swap-spread | The same swap, each caller in a keyspace of its own | The same writes spread across keyspaces' rows |
| counter | Increments one counter that every caller shares | A rate limit's hot counter, one statement |
| lease | Acquires and releases a lease bound to the caller's own session, all sessions in one keyspace | The refresh lease, two changes a watch can see on one keyspace's row |
| notification | Publishes to one topic that one subscriber reads | A settings change's path, each publish numbering its topic's message log and notifying, [ADR-1034](../decisions/1034-postgresql-notifications-and-watches-are-numbered-in-the-writing-transaction-kept-in-a-bounded-log-and-woken-by-notify.md) |
| record-watch | Swaps the caller's own record under a prefix that one watcher reads | A watch's cost in one keyspace, each change writing the change log and waking the listener |
| record-watch-spread | Swaps the caller's own record in a keyspace of its own, each keyspace with one watcher | The notifying changes per second the database sustains with every channel listened to, the measure of [ADR-1034](../decisions/1034-postgresql-notifications-and-watches-are-numbered-in-the-writing-transaction-kept-in-a-bounded-log-and-woken-by-notify.md) |

## Results

Run on 2026-11-29 on an Intel(R) Core(TM) i7-10700K CPU @ 3.80GHz with 16 logical processors, Microsoft Windows 11 Pro
10.0.26300, and Docker Desktop's engine 29.8.2 with 16 CPUs and 31.3 GiB of memory, against the images `postgres:19.0`
and `postgres:15.20`, from a Release build. Each server keeps its data directory in memory, with `fsync`,
`full_page_writes` and `synchronous_commit` on, so a commit's flush writes no disk; on a server whose data is on disk,
each commit also waits for its flush while it holds its keyspace's row.

Concurrency 32, warm-up 2 s and 10 s measured per workload.

| Server | Workload | Ops/s | p50 (ms) | p90 (ms) | p99 (ms) | Max (ms) | Errors | Delivered | Resyncs |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| postgresql-19 | occurrence | 12,603 | 2.23 | 4.18 | 7.24 | 31.71 | 0 | - | - |
| postgresql-19 | record-swap | 744 | 29.68 | 86.66 | 169.45 | 353.11 | 0 | - | - |
| postgresql-19 | record-swap-spread | 4,426 | 6.86 | 10.09 | 14.94 | 47.89 | 0 | - | - |
| postgresql-19 | counter | 8,448 | 2.86 | 7.62 | 14.51 | 34.12 | 0 | - | - |
| postgresql-19 | lease | 513 | 61.05 | 64.58 | 81.43 | 93.90 | 0 | - | - |
| postgresql-19 | notification | 3,260 | 7.14 | 21.16 | 41.10 | 91.23 | 0 | 39,307 of 39,307 | 0 |
| postgresql-19 | record-watch | 680 | 35.52 | 81.51 | 187.70 | 494.27 | 0 | 8,291 of 8,291 | 0 |
| postgresql-19 | record-watch-spread | 2,634 | 11.61 | 17.51 | 24.36 | 67.78 | 0 | 31,477 of 31,477 | 0 |
| postgresql-15 | occurrence | 11,482 | 2.44 | 4.59 | 8.08 | 44.52 | 0 | - | - |
| postgresql-15 | record-swap | 717 | 25.10 | 79.18 | 325.92 | 802.56 | 0 | - | - |
| postgresql-15 | record-swap-spread | 4,267 | 7.09 | 10.49 | 15.63 | 64.48 | 0 | - | - |
| postgresql-15 | counter | 8,403 | 2.90 | 7.60 | 14.69 | 42.69 | 0 | - | - |
| postgresql-15 | lease | 512 | 61.11 | 66.19 | 78.44 | 91.02 | 0 | - | - |
| postgresql-15 | notification | 3,028 | 7.58 | 23.10 | 45.37 | 88.68 | 0 | 36,518 of 36,518 | 0 |
| postgresql-15 | record-watch | 621 | 28.61 | 57.06 | 495.97 | 3225.28 | 0 | 7,568 of 7,568 | 0 |
| postgresql-15 | record-watch-spread | 2,578 | 11.79 | 17.74 | 25.34 | 63.22 | 0 | 30,625 of 30,625 | 0 |

### One caller

The workloads that hold one keyspace's row or have a subscriber, run with one caller:
`dotnet run -c Release --project benchmarks/NCode.Coordination.PostgreSql.Benchmarks -- --workload record-swap --workload notification --workload record-watch --concurrency 1 --output artifacts/benchmarks/postgresql-one-caller.md`.

Concurrency 1, warm-up 2 s and 10 s measured per workload.

| Server | Workload | Ops/s | p50 (ms) | p90 (ms) | p99 (ms) | Max (ms) | Errors | Delivered | Resyncs |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| postgresql-19 | record-swap | 580 | 1.65 | 2.07 | 2.61 | 6.93 | 0 | - | - |
| postgresql-19 | notification | 1,367 | 0.70 | 0.86 | 1.17 | 6.04 | 0 | 16,359 of 16,359 | 0 |
| postgresql-19 | record-watch | 567 | 1.70 | 2.03 | 2.61 | 8.25 | 0 | 6,805 of 6,805 | 0 |
| postgresql-15 | record-swap | 596 | 1.61 | 1.96 | 2.42 | 7.43 | 0 | - | - |
| postgresql-15 | notification | 1,308 | 0.73 | 0.90 | 1.20 | 7.69 | 0 | 15,845 of 15,845 | 0 |
| postgresql-15 | record-watch | 562 | 1.72 | 2.04 | 2.58 | 9.56 | 0 | 6,683 of 6,683 | 0 |

## Reading

- **A keyspace's watched writes ([ADR-1032](../decisions/1032-the-postgresql-provider-runs-each-operation-as-one-statement-or-one-short-transaction-of-constant-sql.md)).**
  With 32 callers in one keyspace, `record-swap` runs at 744 operations a second on PostgreSQL 19 and 717 on
  PostgreSQL 15; `record-swap-spread`, with a keyspace per caller, runs at 4,426 and 4,267, so one keyspace sustains
  17% and 17% of what the same callers sustain across keyspaces. With one caller, a swap takes 1.65 ms at the median on
  PostgreSQL 19 and 1.61 ms on PostgreSQL 15, 580 and 596 swaps a second. Every change a watch can see in a keyspace
  waits for the one before it to commit and release the keyspace's row, so a keyspace's watched writes are limited by
  how long each transaction holds that row, as ADR-1032 expects; it estimates the limit at the order of a thousand such
  writes a second, and this run measures 744 on PostgreSQL 19. Its condition is a consumer that needs more than that on
  one keyspace; such a consumer spreads its writes across keyspaces, as `record-swap-spread` does.
- **Notifying changes ([ADR-1034](../decisions/1034-postgresql-notifications-and-watches-are-numbered-in-the-writing-transaction-kept-in-a-bounded-log-and-woken-by-notify.md)).**
  With a keyspace and a watcher per caller, `record-watch-spread` commits 2,634 notifying changes a second on
  PostgreSQL 19 and 2,578 on PostgreSQL 15, 60% and 60% of the same writes with no watcher in `record-swap-spread`. The
  watchers receive 31,477 of 31,477 and 30,625 of 30,625, and one topic's subscriber receives 39,307 of 39,307 and
  36,518 of 36,518 of the messages published at 3,260 and 3,028 a second, with no resync on either server, so the
  change log and the wake-ups keep every subscriber current and ADR-1034's condition that resyncs dominate a
  subscriber's work isn't met. The run measures the database's notifying commits, not what the log's rows and wake-ups
  take from a consumer's other work on the same database, the record's other condition.
- **A keyspace's growth ([ADR-1033](../decisions/1033-postgresql-state-lives-in-tables-the-provider-migrates-shared-by-every-keyspace-with-each-keyspaces-revision-on-its-row.md)).**
  Each run holds one record or session per caller, at most 32, and each log holds at most one run's entries, so these
  numbers don't speak to tables grown large or to a log near its retention.
