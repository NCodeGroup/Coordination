# 1068. The etcd and Consul providers ship in the first stable release as stable packages

- **Status:** Proposed
- **Date:** 2026-12-28
- **Deciders:** NCode Group
- **Amends:** 1038, 1046

## Context

[ADR-1038](1038-the-consul-provider-may-ship-in-a-prerelease-and-the-first-stable-release-never-waits-for-it.md) and
[ADR-1046](1046-the-etcd-provider-may-ship-in-a-prerelease-and-the-first-stable-release-never-waits-for-it.md) let each
provider land story by story and ship in a prerelease, so the first stable release never waited for either. Both
reasons for that have gone:

- **F1. Nothing is left to wait for.** The epics [#35](https://github.com/NCodeGroup/Coordination/issues/35) and
  [#77](https://github.com/NCodeGroup/Coordination/issues/77) are closed. Each provider serves its primitives, declares
  its guarantees and profiles, and passes the conformance kit and its fault runs against servers in Docker; each has a
  benchmark and a page on the documentation site.
- **F2. Both contracts have met four servers.** The reason for landing them before the first stable release was to
  test the contracts against servers with other models before they freeze. That test has run, and no contract changed
  after it.
- **F3. A stable release freezes each provider's configurator, options and profiles.** What ships is what a host
  depends on, and every public API is tracked in its `PublicAPI` files.
- **F4. A package's label must say what it promises.** A prerelease label on a package the project has finished tells a
  host to wait for something that isn't coming.

## Decision

**The etcd and Consul providers ship in 1.0.0 as stable packages, with the same promise as the RESP and PostgreSQL
providers. No package, readme or page labels either of them prerelease, experimental or preview.**

1. **Both are in 1.0.0.** `NCode.Coordination.Etcd` and `NCode.Coordination.Consul` take the version of every other
   package from `version.json`, as ADR-1007 rule 1 has every package do, and the release story of
   [#226](https://github.com/NCodeGroup/Coordination/issues/226) waits for them as it waits for the rest.
2. **Declarations stay honest.** A primitive a provider doesn't serve is declared unsupported with its reason
   ([ADR-1002](1002-primitives-declare-guarantees-and-the-composition-refuses-a-requirement-no-provider-meets.md)
   rule 3), which is a statement about the provider, not a prerelease label.
3. **The labels match.** The README, the package readmes and the site describe both providers as they describe the RESP
   and PostgreSQL providers, with no prerelease wording.
4. **Scope.** This record amends ADR-1038 and ADR-1046, and with them ADR-1007 rule 5, for these two providers. Vendor
   profiles beyond those declared, and the native server, follow ADR-1007 rule 5.

## Options considered

- **Keep both in a prerelease.** Rejected: the work that justified it is done, and a stable release would then carry
  two packages whose label contradicts the epics that closed.
- **Ship one in 1.0.0 and the other in a prerelease.** Rejected: the two providers met the same tests and are
  finished to the same degree.
- **Ship both in 1.0.0.** Chosen: it meets F1 to F4.

## Consequences

- Each provider's configurator, options and profile declarations are frozen with 1.0.0.
- Every package carries the same version and the same label.
- You chose wrong if the first consumer finds that a contract must break for etcd or Consul. Then a record that
  replaces this one keeps that package out of a stable release until it is whole.

## References

- [ADR-1002](1002-primitives-declare-guarantees-and-the-composition-refuses-a-requirement-no-provider-meets.md),
  [ADR-1007](1007-the-first-stable-release-carries-the-whole-model-proven-on-three-providers-and-by-its-first-consumer.md),
  [ADR-1038](1038-the-consul-provider-may-ship-in-a-prerelease-and-the-first-stable-release-never-waits-for-it.md) and
  [ADR-1046](1046-the-etcd-provider-may-ship-in-a-prerelease-and-the-first-stable-release-never-waits-for-it.md)
- [Design: D8. First stable release](../designs/coordination.md#d8-first-stable-release)
- Epic [#226](https://github.com/NCodeGroup/Coordination/issues/226)
