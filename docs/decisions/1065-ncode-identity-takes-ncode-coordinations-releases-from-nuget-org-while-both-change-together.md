# 1065. NCode.Identity takes NCode.Coordination's releases from nuget.org while both change together

- **Status:** Proposed
- **Date:** 2026-12-24
- **Deciders:** NCode Group
- **Amends:** 1007

## Context

[ADR-1007](1007-the-first-stable-release-carries-the-whole-model-proven-on-three-providers-and-by-its-first-consumer.md)
rule 3 cuts the first stable release after NCode.Identity runs on prerelease packages, and leaves how it consumes them
to the design's [Q1](../designs/coordination.md#open-questions): prerelease packages from a feed, or a source
dependency. Both repositories change together during the first-consumer adoption phase
([NCodeGroup/planning#4](https://github.com/NCodeGroup/planning/issues/4)): an adoption story in NCode.Identity can
find a contract that needs changing here, which a pre-release project changes in place
([ADR-0015](project-template/0015-a-pre-release-project-describes-the-product-as-it-is.md)).

A pre-release package here is an unlabelled 0.y.z release. Its version carries no prerelease label
([ADR-0075](project-template/0075-a-releases-version-carries-no-prerelease-label.md)); only a commit that isn't a
release packs a labelled version, such as `0.35.0-g51188862ea` on a commit after v0.35.0
([ADR-0138](project-template/0138-package-versions-come-from-version-json-through-nerdbank-gitversioning.md)). Every
merged pull request whose description has a `Release:` line is tagged, and the tag's publish workflow pushes each
package to nuget.org through trusted publishing, with no stored key. v0.34.0 was listed on nuget.org 46 minutes after
its pull request merged, and v0.35.0's publish run ended 36 minutes after its merge (2026-12-24). By then nuget.org
listed 39 releases of NCode.Coordination since 2026-11-24, none with a label.

NCode.Identity takes the NCode.Jose, NCode.Secrets and NCode.Buffers products the same way it would take this one: as
packages from nuget.org, never as a `ProjectReference` to a clone or submodule, because a package it publishes would
otherwise depend on a version nuget.org never listed
([NCode.Identity ADR-1544](https://github.com/NCodeGroup/Identity/blob/v0.17.1/docs/decisions/1544-ncode-identity-references-the-ncode-jose-product-only-as-packages-from-nuget-org.md)),
each pinned at one release in its `Directory.Packages.props` and taken in a plan
([NCode.Identity ADR-1545](https://github.com/NCodeGroup/Identity/blob/v0.17.1/docs/decisions/1545-ncode-identity-takes-the-ncode-jose-and-ncode-secrets-products-releases-through-directory-packages-props.md)).
It publishes its own unlabelled packages to nuget.org and treats warnings as errors, so a package of its that depends
on a labelled version fails to pack with NU5104, "a stable release of a package should not have a prerelease
dependency". Both repositories' `nuget.config` clear every source but nuget.org.

The forces:

- **F1. A contract change reaches NCode.Identity within hours.** An adoption story waits on it.
- **F2. NCode.Identity's own packages stay publishable**, which rules out a dependency on a version nuget.org never
  listed or one with a label.
- **F3. No credentials.** Both repositories and every contributor's machine restore from nuget.org alone.
- **F4. Each repository's CI builds only itself**, under its own analyzers and gate.
- **F5. Local development across both** lets a change here be tried in NCode.Identity before it is released.
- **F6. The first stable release replaces the prerelease** without changing how NCode.Identity consumes it.

## Decision

**NCode.Identity consumes NCode.Coordination as released 0.y.z packages from nuget.org, the feed this repository
already publishes to, pinned at one release and taken in a plan, while both repositories change together; it never
takes a source dependency, a private feed or a package of an unreleased commit.**

1. **Versioning.** NCode.Identity pins every NCode.Coordination package it references at the same release in its
   `Directory.Packages.props`, as ADR-1545 does for the NCode.Jose products, with no version range. Each release here
   is an unlabelled 0.y.z version from `version.json`, and any minor release may change a contract in place.
2. **The feed and its credentials.** The feed is nuget.org, through the publish workflow every release tag already
   runs. Neither repository adds a package source, a token or a `nuget.config` entry.
3. **CI in both repositories.** This repository's CI and release workflows stay as they are. NCode.Identity's CI
   restores the pinned release from nuget.org and builds only its own code; it checks out no second repository.
4. **Taking a change.** A change NCode.Identity needs lands here in a pull request with a `Release:` line, ships in
   that release, and is taken in NCode.Identity by a plan whose first step is
   `Take NCodeGroup/Coordination <version>`, raising every pin together and adapting NCode.Identity's code in the
   same plan. NCode.Identity takes these packages without the dependency cooldown, as an explicit, commented
   exception for packages of its own organization
   ([ADR-0009](project-template/0009-new-dependency-versions-wait-a-cooldown.md)).
5. **Local development across both.** To try an unreleased change, a contributor packs this repository into a local
   folder with `dotnet pack --output <folder>`, raises NCode.Identity's pins on their machine to the version that
   packed, such as `0.35.0-g51188862ea`, and restores with `dotnet restore -p:RestoreAdditionalProjectSources=<folder>`.
   The edited pins and the folder are never committed. NuGet's global packages folder keeps a version once restored,
   so packing again on the same commit needs that version removed from it first.
6. **The first stable release.** It is tagged here as v1.0.0 and published to nuget.org like every release before it,
   and NCode.Identity takes it with the same `Take` plan; nothing about the feed, the pins or CI changes.

The decision holds while:

- a release reaches nuget.org within about an hour of its pull request merging;
- releases carry no prerelease label;
- nuget.org is the only package source either repository needs; and
- the adoption stories can wait for a release at each contract change.

## Options considered

- **Released 0.y.z packages from nuget.org.** Chosen: it meets F2, F3, F4 and F6 with no new mechanism, and F1 and
  F5 through the release workflow and a local folder.
- **Packages of every commit, with a prerelease label, on GitHub Packages or another feed.** Rejected: GitHub
  Packages' NuGet registry needs a personal access token (classic) to install even a public package, on every
  machine and in NCode.Identity's CI (F3); NCode.Identity's own packages could not depend on a labelled version
  (F2); and the first stable release would move NCode.Identity to another feed (F6).
- **A source dependency: a submodule or sibling clone referenced with `ProjectReference`.** Rejected: NCode.Identity's
  packages would depend on versions nuget.org never listed (F2); its CI would check out and build this repository
  under its own analyzers and warnings as errors (F4); its ADR-1544 rejects the same option for the NCode.Jose
  product; and the first stable release would replace every project reference with a package (F6).

## Consequences

- A contract change NCode.Identity needs costs a release here and a `Take` plan there, about an hour apart at the
  least, instead of one commit across both.
- Every release here may break NCode.Identity's build until its next `Take` plan adapts it, which happens only when
  NCode.Identity chooses to take the release.
- This repository's release cadence stays one release per pull request that changes what a package carries
  ([ADR-0032](project-template/0032-a-plan-is-released-only-when-it-changes-what-a-release-ships.md)), and the
  adoption phase adds to it.
- You chose wrong if the adoption stories stall on release round-trips, or if nuget.org publishing stops for this
  repository. Then a record that replaces this one weighs a feed of labelled per-commit packages for development
  against NU5104, while NCode.Identity publishes only from releases that pin nuget.org versions.

## References

- [ADR-1007](1007-the-first-stable-release-carries-the-whole-model-proven-on-three-providers-and-by-its-first-consumer.md):
  The first stable release carries the whole model, proven on three providers and by its first consumer
- Project-template [ADR-0009](project-template/0009-new-dependency-versions-wait-a-cooldown.md),
  [ADR-0015](project-template/0015-a-pre-release-project-describes-the-product-as-it-is.md),
  [ADR-0032](project-template/0032-a-plan-is-released-only-when-it-changes-what-a-release-ships.md),
  [ADR-0075](project-template/0075-a-releases-version-carries-no-prerelease-label.md) and
  [ADR-0138](project-template/0138-package-versions-come-from-version-json-through-nerdbank-gitversioning.md)
- NCode.Identity
  [ADR-1544](https://github.com/NCodeGroup/Identity/blob/v0.17.1/docs/decisions/1544-ncode-identity-references-the-ncode-jose-product-only-as-packages-from-nuget-org.md)
  and
  [ADR-1545](https://github.com/NCodeGroup/Identity/blob/v0.17.1/docs/decisions/1545-ncode-identity-takes-the-ncode-jose-and-ncode-secrets-products-releases-through-directory-packages-props.md)
- [NU5104](https://learn.microsoft.com/nuget/reference/errors-and-warnings/nu5104), read 2026-12-24
- [GitHub Packages: working with the NuGet registry](https://docs.github.com/packages/working-with-a-github-packages-registry/working-with-the-nuget-registry),
  read 2026-12-24
- [NCode.Coordination on nuget.org](https://www.nuget.org/packages/NCode.Coordination), read 2026-12-24
- [Design: Open Questions](../designs/coordination.md#open-questions) and
  [Rollout and Phases](../designs/coordination.md#rollout-and-phases)
- Issue [#195](https://github.com/NCodeGroup/Coordination/issues/195)
