# 1036. The local gate runs the server suites in Docker, as CI does

- **Status:** Proposed
- **Date:** 2026-11-28
- **Deciders:** NCode Group

## Context

The RESP and PostgreSQL providers' tests run against real servers only when `NCODE_COORDINATION_RESP_SERVERS` and
`NCODE_COORDINATION_POSTGRESQL_SERVERS` are `docker`, the one value either acts on; Testcontainers then starts the
servers in Docker.
Without the variables those suites skip, and the rest of the solution stays hermetic. CI sets both to `docker` in
`.github/workflows/ci.yml`, so its gate runs every suite.

`./build/dod.ps1`, the project template's gate, ends with a Coverage stage that fails below 90% of the statements or
80% of the branches. With the server suites skipped, the providers' code is mostly unexercised and statement coverage
falls to about 77% (measured on 2026-11-28), so a local gate without the servers fails where CI passes. The gate is
also what `/ship-plan` and the other workflow commands run before every push, and what executors run in Done-when
commands.

## Decision

**The local gate runs the server suites in Docker, as CI does: `build/env.ps1` sets both variables to `docker`
unless the shell already sets them, and the Landing section of `AGENTS.md` names it as the `prelude` the workflow
commands dot-source before the gate and each Done-when command.**

1. **One gate.** The local gate and CI's run the same suites against the same kind of servers, so a change that
   passes locally passes CI's coverage too.
2. **Docker is a prerequisite.** `CONTRIBUTING.md` lists a running Docker for the gate, and `AGENTS.md`'s Definition
   of Done says to dot-source `build/env.ps1` first.
3. **A shell can opt out.** A variable the shell already sets wins, so a contributor can set either to another value,
   such as `skip`, to skip that suite; the Coverage stage then fails, as it does without the servers.

## Options considered

- **Skip the Coverage stage locally.** Rejected: the gate would pass changes that CI's coverage then fails, and
  `build/dod.ps1` is template-owned, so its stages can't be split per project.
- **A lower local threshold, or coverage that excludes the providers.** Rejected: two definitions of done, and the
  providers' code is where coverage matters most.
- **Server suites as a separate opt-in check.** Rejected: the gate's own Coverage stage still counts the providers'
  code, so the container-free gate fails either way.

## Consequences

- The local gate needs Docker running and takes about two minutes.
- The gate depends on containers starting: a host port taken between the moment a RESP test picks it and the moment
  Docker binds it fails the run
  ([#63](https://github.com/NCodeGroup/Coordination/issues/63)).
- Server tests have to be independent of transport timing and the host's speed, as
  [#59](https://github.com/NCodeGroup/Coordination/issues/59) made them, because every local gate runs them.

## References

- [#15](https://github.com/NCodeGroup/Coordination/issues/15): the gate's Coverage stage runs from a plan's worktree.
- `build/env.ps1`, the `prelude` line of `AGENTS.md`'s Landing section, and `.github/workflows/ci.yml`.
- Project-template [ADR-0021](project-template/0021-tooling-is-written-in-nodejs-then-go-then-powershell.md): the
  prelude is PowerShell, the one language a dot-sourced script can be.
