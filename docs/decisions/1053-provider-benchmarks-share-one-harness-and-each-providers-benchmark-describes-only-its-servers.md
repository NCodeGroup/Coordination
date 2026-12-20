# 1053. Provider benchmarks share one harness, and each provider's benchmark describes only its servers

- **Status:** Proposed
- **Date:** 2026-11-29
- **Deciders:** NCode Group
- **Amends:** 1044

## Context

[ADR-1044](1044-a-providers-benchmark-is-a-load-harness-of-its-own-run-on-demand-against-servers-in-docker.md) gives
each provider a benchmark of its own: a console project that drives the provider through the composition with
concurrent callers in a closed loop, runs the workloads the provider's records name and writes a Markdown report.

Of such a project, only the servers are the provider's own: which images start, how a container is reached and how the
provider is registered. The command-line options, the closed loop, the latency statistics, the subscriber tally, the
report and every workload use the primitives' interfaces alone, so they run unchanged on every provider. The PostgreSQL
benchmark ([#54](https://github.com/NCodeGroup/Coordination/issues/54)) needs all of them, and so do the Consul and
etcd benchmarks. A copy per provider needs the same tests written again, and copies drift: a fix to the loop or a
column added to the report reaches one provider only, and their numbers stop being measured alike.

## Decision

**The benchmarks share one harness, a library that holds everything that isn't a provider's own; each provider's
benchmark is a console project that describes its servers and names the workloads it runs.**

1. **The harness.** `benchmarks/NCode.Coordination.Benchmarks` is a library in the solution, never packed. It holds the
   options, the closed loop, the statistics, the subscriber tally, the workloads, the report and the command that runs
   them. Its tests, `tests/NCode.Coordination.Benchmarks.Tests`, run every workload against the in-process provider, so
   the harness is tested without Docker.
2. **A provider's benchmark.** `benchmarks/NCode.Coordination.<Provider>.Benchmarks` is the console project of
   ADR-1044 rule 1. It gives the harness each server's name, the flag that takes a running server's address, how it
   starts the server in Docker from the images the provider's tests pin and how it registers the provider, and it names
   the workloads it runs. Its tests hold the smoke run against Docker of ADR-1044 rule 7.
3. **A workload is written once.** Every workload lives in the harness, written against the primitives' interfaces,
   and a provider's benchmark runs the ones its records name. A workload reaches a provider only when that provider's
   benchmark names it, so a recorded run stays complete.

## Options considered

- **One shared harness library.** Chosen: the loop, the statistics and the report are written and tested once, and
  every provider's numbers are measured by the same code.
- **A copy of the harness in each provider's benchmark.** Rejected: each copy needs the same tests again, and a fix or
  a new column reaches one provider only.
- **The harness's files compiled into each benchmark by link.** Rejected: the same code compiles into every benchmark,
  its tests run once per copy or not at all, and a benchmark's own files are no longer apart from the shared ones.

## Consequences

- The Consul and etcd benchmarks are a project each that holds only their servers and their list of workloads.
- The harness's public types are what a provider's benchmark uses: the command, the description of a provider and its
  servers, and the workloads' names; everything else stays internal to it.
- A provider's benchmark tests run only against Docker, and the harness's tests cover the rest.
- You chose wrong if a provider needs a measure the shared loop can't express, such as the open loop at a fixed rate
  that ADR-1044's consequences name; then the harness gains it as an option every provider can use.

## References

- [ADR-1044](1044-a-providers-benchmark-is-a-load-harness-of-its-own-run-on-demand-against-servers-in-docker.md):
  A provider's benchmark is a load harness of its own, run on demand against servers in Docker.
- [#37](https://github.com/NCodeGroup/Coordination/issues/37) and
  [#54](https://github.com/NCodeGroup/Coordination/issues/54)
