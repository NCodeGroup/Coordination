# 1070. The RESP suites run against an existing server that a variable names, and skip the runs that drop connections

- **Status:** Proposed
- **Date:** 2026-12-30
- **Deciders:** NCode Group

## Context

The RESP provider's conformance suites run against Valkey and Garnet servers that Testcontainers starts in Docker,
when `NCODE_COORDINATION_RESP_SERVERS` is `docker` (ADR-1036). A managed service, such as Amazon ElastiCache
Serverless for Valkey, can't run in Docker: a test of it needs a server that already exists, reached from inside its
network with TLS and credentials, and the service bills its owner while it runs. Only a maintainer starts such a run,
and never a pull request's checks.

The suites' runs that drop connections find the provider's connections with `CLIENT LIST` and end them with
`CLIENT KILL` (ADR-1030). AWS's list of the commands a serverless cache supports names neither, so on such a service
those runs can't drop anything.

## Decision

**The RESP tests hold a second set of the conformance suites, which run against the existing Valkey server that
`NCODE_COORDINATION_RESP_EXISTING_SERVER` names by a StackExchange.Redis configuration string and skip while it is
unset; their target drops no connection, so the runs that drop connections skip there.**

1. **Off by default.** Each existing-server test skips, naming the variable, while the variable is unset, empty or
   white space. Neither `build/env.ps1` nor CI sets it, so the gate and the pull request checks never reach a server
   outside Docker.
2. **A configuration string.** The variable holds what `ConfigurationOptions.Parse` reads, so one value names the
   endpoint, `ssl=true`, the user and the password. No skip reason holds it.
3. **The Valkey profile.** The suites run the provider with the Valkey profile and its startup probe, as a host
   would, so a probe that fails fails every test.
4. **No drop.** The target has no way to drop connections, so the kit's runs that drop connections skip with the
   kit's own reason, on every server, whether it refuses `CLIENT LIST` and `CLIENT KILL` or not.
5. **Results in the readme.** A run against a managed service records in the provider's readme the service, its
   Valkey version, the date of the run, and each run that skipped or failed, with its cause.

## Options considered

1. **Drop with the client's simulated failure.** StackExchange.Redis can fail its own connections without the
   server's help, but ADR-1030 rejected it: the server never sees the drop, so the runs would prove the client's
   recovery, not the provider's from a real server's fault.
2. **A new value of `NCODE_COORDINATION_RESP_SERVERS`.** One variable would then hold both `docker` and a
   configuration string, and could not start the Docker suites and name an existing server at once; a variable of
   its own keeps the two apart.
3. **Try `CLIENT LIST` and skip only when the server refuses it.** It would drop connections where a server allows
   it, but a run's counts would then depend on the server's command list, and the servers that allow it, Valkey and
   Garnet in Docker, already run the drops.
4. **A target of the existing server's own that drops nothing.** The chosen option: the same counts on every
   server, and no command beyond what a host's own provider sends.

## Consequences

- A maintainer runs the suites against a managed service with the variable set and `NCODE_COORDINATION_RESP_SERVERS`
  set to any value but `docker`, from a machine that reaches the server, as `CONTRIBUTING.md` says.
- A run against an existing server never proves recovery from a dropped connection; the Docker suites, the restart
  tests and the failover tests prove it on Valkey and Garnet.
- A StackExchange.Redis connection failure can name the endpoint in its message, so whoever records a failed run
  removes the endpoint first.
- Each test writes under a keyspace of its own, and the keys of counters and sequences have no time to live, so they
  stay on the server after the run; a run against a cache that holds other data leaves them beside it.

## References

- [ADR-1030](1030-the-resp-providers-runs-drop-its-own-connections-restart-and-fail-over-servers-of-their-own-and-repeat-every-suite-on-clusters.md):
  The RESP provider's runs drop its own connections, restart and fail over servers of their own, and repeat every
  suite on clusters
- [ADR-1036](1036-the-local-gate-runs-the-server-suites-in-docker-as-ci-does.md): The local gate runs the server
  suites in Docker, as CI does
- [Amazon ElastiCache: Supported and restricted Valkey, Memcached, and Redis OSS commands](https://docs.aws.amazon.com/AmazonElastiCache/latest/dg/SupportedCommands.html)
