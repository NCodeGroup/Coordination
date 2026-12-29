# 1038. The Consul provider may ship in a prerelease, and the first stable release never waits for it

- **Status:** Proposed (amended by 1068)
- **Date:** 2026-11-29
- **Deciders:** NCode Group
- **Amends:** 1007

## Context

[ADR-1007](1007-the-first-stable-release-carries-the-whole-model-proven-on-three-providers-and-by-its-first-consumer.md)
rule 5 ships the etcd and Consul providers after the first stable release, and the design's
[Rollout and Phases](../designs/coordination.md#rollout-and-phases) follow it with the Consul provider in phase 6. Its
rule 4 makes those providers add packages and declarations only.
[#77](https://github.com/NCodeGroup/Coordination/issues/77) splits the Consul provider into stories
[#79](https://github.com/NCodeGroup/Coordination/issues/79) to
[#84](https://github.com/NCodeGroup/Coordination/issues/84), and none of them changes a contract. The project is
pre-release
([ADR-0015](project-template/0015-a-pre-release-project-describes-the-product-as-it-is.md)): its 0.x releases go to
nuget.org, and a story that changes what a package carries ships in the next release
([ADR-0032](project-template/0032-a-plan-is-released-only-when-it-changes-what-a-release-ships.md)). When the stories
land depends on these forces:

- **F1. The first stable release isn't delayed.** It is rule 5's reason for putting the provider after it.
- **F2. A fourth server with another model tests the contracts in code before they freeze.** Consul has no key expiry,
  no value comparisons and no history, so it shows a misfit earlier than documentation can.
- **F3. A stable release freezes the provider's configurator, options and profiles.** What ships in it is what a host
  depends on.
- **F4. A story is one plan, one pull request and at most one release.**
  ([ADR-0042](project-template/0042-work-is-planned-as-epics-stories-and-plan-steps-on-a-kanban-flow.md),
  [ADR-0051](project-template/0051-issues-take-jiras-names-epic-story-task-bug-and-sub-task.md))

## Decision

**The Consul provider's stories land as they are ready, before or after the first stable release, each shipping in the
next release. The first stable release carries the provider once its foundation has landed, and never waits for any of
its stories.**

1. **Stories land as they are ready.** Each story of
   [#77](https://github.com/NCodeGroup/Coordination/issues/77) merges once reviewed and ships in the next release. The
   package exists from the foundation story,
   [#79](https://github.com/NCodeGroup/Coordination/issues/79), on; until a later story builds a primitive, the
   provider declares it unsupported, with the reason that its story hasn't landed
   ([ADR-1002](1002-primitives-declare-guarantees-and-the-composition-refuses-a-requirement-no-provider-meets.md)
   rule 3).
2. **What the first stable release carries.** Cut after
   [#79](https://github.com/NCodeGroup/Coordination/issues/79) has landed, it carries the package with every primitive
   the landed stories built and the declarations they prove; each later story ships in a minor release, adding a
   primitive's implementation and declaration, which ADR-1007 rule 4 makes additive. Cut before
   [#79](https://github.com/NCodeGroup/Coordination/issues/79) has landed, it carries nothing of the provider, whose
   package ships first in a minor release.
3. **No wait.** Neither the first-consumer adoption phase nor the cut of the first stable release waits for a Consul
   story.
4. **The contracts stay.** The provider adds a package and declarations (ADR-1007 rule 4). A contract it shows wrong
   before the first stable release changes in place (project-template
   [ADR-0015](project-template/0015-a-pre-release-project-describes-the-product-as-it-is.md)); after it, a further
   operation arrives as an additional interface
   ([ADR-1012](1012-each-primitive-is-an-interface-whose-operations-are-named-with-the-guarantee-dimensions-they-carry.md)'s
   consequences).
5. **Scope.** This record amends ADR-1007 rule 5 for the Consul provider only. The etcd provider's landing is its own
   record's ([#70](https://github.com/NCodeGroup/Coordination/issues/70)); vendor profiles beyond the RESP provider's
   two, primitives and recipes the design doesn't list, and the native server follow ADR-1007 rule 5.

## Options considered

- **A minor release after the first stable release (rule 5).** Rejected: a misfit the documentation check missed, such
  as a session's 10-second minimum against a shorter time to live, would cost an additional interface instead of an
  in-place change, and ready stories would wait.
- **A prerelease, holding the first stable release for the whole provider.** Rejected: it delays every consumer for a
  provider none needs yet.
- **A prerelease, keeping the package out of the first stable release until
  [#84](https://github.com/NCodeGroup/Coordination/issues/84) lands.** Rejected: every package takes one version from
  `version.json`, so leaving one out needs a packing switch the release must remember, while declarations already say
  what isn't built.
- **Stories land as ready.** Chosen: it meets F1, F2 and F4, and pays F3 only for the foundation story,
  [#79](https://github.com/NCodeGroup/Coordination/issues/79).

## Consequences

- The Consul stories start once these records land, without waiting for the adoption phase.
- A story that finds a contract wrong before the first stable release changes it for every provider and the
  conformance kit.
- The first stable release may carry a provider that declares some primitives unsupported, which a host that requires
  them learns at startup (ADR-1002).
- You chose wrong if a later story has to break the configurator or a profile type after the first stable release. Then
  a record that replaces this one keeps the package out of a stable release until the provider is whole.

## References

- [ADR-1002](1002-primitives-declare-guarantees-and-the-composition-refuses-a-requirement-no-provider-meets.md),
  [ADR-1007](1007-the-first-stable-release-carries-the-whole-model-proven-on-three-providers-and-by-its-first-consumer.md),
  [ADR-1012](1012-each-primitive-is-an-interface-whose-operations-are-named-with-the-guarantee-dimensions-they-carry.md)
- Project-template [ADR-0015](project-template/0015-a-pre-release-project-describes-the-product-as-it-is.md),
  [ADR-0032](project-template/0032-a-plan-is-released-only-when-it-changes-what-a-release-ships.md),
  [ADR-0042](project-template/0042-work-is-planned-as-epics-stories-and-plan-steps-on-a-kanban-flow.md) and
  [ADR-0051](project-template/0051-issues-take-jiras-names-epic-story-task-bug-and-sub-task.md)
- [Design: Rollout and Phases](../designs/coordination.md#rollout-and-phases)
- Issues [#77](https://github.com/NCodeGroup/Coordination/issues/77) and
  [#70](https://github.com/NCodeGroup/Coordination/issues/70)
