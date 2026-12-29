# 1046. The etcd provider may ship in a prerelease, and the first stable release never waits for it

- **Status:** Proposed (amended by 1068)
- **Date:** 2026-11-29
- **Deciders:** NCode Group
- **Amends:** 1007

## Context

[ADR-1007](1007-the-first-stable-release-carries-the-whole-model-proven-on-three-providers-and-by-its-first-consumer.md)
rule 5 ships the etcd provider after the first stable release, and the design's D8 and
[Rollout and Phases](../designs/coordination.md#rollout-and-phases) start it on a consumer's need for a guarantee that
holds across failover. Its rule 4 makes the provider add a package and declarations only.
[ADR-1038](1038-the-consul-provider-may-ship-in-a-prerelease-and-the-first-stable-release-never-waits-for-it.md)
decides the Consul provider's landing and leaves etcd's to this record.
[#35](https://github.com/NCodeGroup/Coordination/issues/35) splits the provider into stories
[#71](https://github.com/NCodeGroup/Coordination/issues/71) to
[#76](https://github.com/NCodeGroup/Coordination/issues/76), and none of them changes a contract. The project is
pre-release
([ADR-0015](project-template/0015-a-pre-release-project-describes-the-product-as-it-is.md)): its 0.x releases go to
nuget.org, and a story that changes what a package carries ships in the next release
([ADR-0032](project-template/0032-a-plan-is-released-only-when-it-changes-what-a-release-ships.md)). When the stories
land depends on these forces:

- **F1. The first stable release isn't delayed.** It is rule 5's reason for putting the provider after it.
- **F2. A server with leases, a store-wide revision, multi-key transactions and a history, and with limits of its own,
  tests the contracts in code before they freeze.** etcd grants whole-second leases with a 2-second floor, takes 128
  operations in a transaction and 1.5 MiB in a request (the etcd System limits page, and a test run on 2026-11-29 that
  granted a 1-second lease 2 seconds, took 128 operations and refused 129), so it shows a misfit earlier than
  documentation can.
- **F3. A stable release freezes the provider's configurator, options and profiles.** What ships in it is what a host
  depends on.
- **F4. A story is one plan, one pull request and at most one release.**
  ([ADR-0042](project-template/0042-work-is-planned-as-epics-stories-and-plan-steps-on-a-kanban-flow.md),
  [ADR-0051](project-template/0051-issues-take-jiras-names-epic-story-task-bug-and-sub-task.md))

## Decision

**The etcd provider's stories land as they are ready, before or after the first stable release, each shipping in the
next release. The first stable release carries the provider once its foundation has landed, and never waits for any of
its stories.**

1. **Stories land as they are ready.** Each story of [#35](https://github.com/NCodeGroup/Coordination/issues/35) merges
   once reviewed and ships in the next release. The package exists from the foundation story,
   [#71](https://github.com/NCodeGroup/Coordination/issues/71), on; until a later story builds a primitive, the
   provider declares it unsupported, with the reason that its story hasn't landed
   ([ADR-1002](1002-primitives-declare-guarantees-and-the-composition-refuses-a-requirement-no-provider-meets.md)
   rule 3).
2. **What the first stable release carries.** Cut after
   [#71](https://github.com/NCodeGroup/Coordination/issues/71) has landed, it carries the package with every primitive
   the landed stories built and the declarations they prove; each later story ships in a minor release, adding a
   primitive's implementation and declaration, which ADR-1007 rule 4 makes additive. Cut before
   [#71](https://github.com/NCodeGroup/Coordination/issues/71) has landed, it carries nothing of the provider, whose
   package ships first in a minor release.
3. **No wait.** Neither the first-consumer adoption phase nor the cut of the first stable release waits for an etcd
   story, and no story waits for a consumer's need.
4. **The contracts stay.** The provider adds a package and declarations (ADR-1007 rule 4). A contract it shows wrong
   before the first stable release changes in place (project-template
   [ADR-0015](project-template/0015-a-pre-release-project-describes-the-product-as-it-is.md)); after it, a further
   operation arrives as an additional interface
   ([ADR-1012](1012-each-primitive-is-an-interface-whose-operations-are-named-with-the-guarantee-dimensions-they-carry.md)'s
   consequences).
5. **Scope.** This record amends ADR-1007 rule 5 for the etcd provider only, as
   [ADR-1038](1038-the-consul-provider-may-ship-in-a-prerelease-and-the-first-stable-release-never-waits-for-it.md)
   does for the Consul provider. Vendor profiles beyond the RESP provider's two, primitives and recipes the design
   doesn't list, and the native server follow ADR-1007 rule 5.

## Options considered

- **A minor release after the first stable release (rule 5).** Rejected: a misfit the documentation check missed, such
  as the 1.5 MiB request limit against a transaction of 64 values of 65,536 bytes, which the 2026-11-29 test run
  refused, would cost an additional interface instead of an in-place change, and ready stories would wait.
- **A prerelease, holding the first stable release for the whole provider.** Rejected: it delays every consumer for a
  provider none needs yet.
- **A prerelease, keeping the package out of the first stable release until
  [#76](https://github.com/NCodeGroup/Coordination/issues/76) lands.** Rejected: every package takes one version from
  `version.json`, so leaving one out needs a packing switch the release must remember, while declarations already say
  what isn't built.
- **A prerelease, waiting for a consumer's need.** Rejected: stories planned and ready would wait, and F2's test of the
  contracts would come late.
- **Stories land as ready.** Chosen: it meets F1, F2 and F4, and pays F3 only for the foundation story,
  [#71](https://github.com/NCodeGroup/Coordination/issues/71).

## Consequences

- The etcd stories start once these records land, without waiting for the adoption phase.
- A story that finds a contract wrong before the first stable release changes it for every provider and the
  conformance kit.
- The first stable release may carry a provider that declares some primitives unsupported, which a host that requires
  them learns at startup (ADR-1002).
- You chose wrong if a later story has to break the configurator or a profile type after the first stable release. Then
  a record that replaces this one keeps the package out of a stable release until the provider is whole.

## References

- [ADR-1002](1002-primitives-declare-guarantees-and-the-composition-refuses-a-requirement-no-provider-meets.md),
  [ADR-1007](1007-the-first-stable-release-carries-the-whole-model-proven-on-three-providers-and-by-its-first-consumer.md),
  [ADR-1012](1012-each-primitive-is-an-interface-whose-operations-are-named-with-the-guarantee-dimensions-they-carry.md),
  [ADR-1038](1038-the-consul-provider-may-ship-in-a-prerelease-and-the-first-stable-release-never-waits-for-it.md)
- Project-template [ADR-0015](project-template/0015-a-pre-release-project-describes-the-product-as-it-is.md),
  [ADR-0032](project-template/0032-a-plan-is-released-only-when-it-changes-what-a-release-ships.md),
  [ADR-0042](project-template/0042-work-is-planned-as-epics-stories-and-plan-steps-on-a-kanban-flow.md) and
  [ADR-0051](project-template/0051-issues-take-jiras-names-epic-story-task-bug-and-sub-task.md)
- [Design: Rollout and Phases](../designs/coordination.md#rollout-and-phases)
- [etcd: System limits](https://etcd.io/docs/v3.7/dev-guide/limit/), read 2026-11-29: a request is at most 1.5 MiB by
  default
- A test run on 2026-11-29 against etcd 3.5.36, 3.6.17 and 3.7.4: a 1-second lease was granted 2 seconds, a transaction
  took 128 operations and refused 129, and a transaction of 64 values of 65,536 bytes was refused
- Issues [#35](https://github.com/NCodeGroup/Coordination/issues/35) and
  [#70](https://github.com/NCodeGroup/Coordination/issues/70)
