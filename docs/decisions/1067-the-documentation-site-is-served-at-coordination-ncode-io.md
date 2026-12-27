# 1067. The documentation site is served at coordination.ncode.io

- **Status:** Proposed
- **Date:** 2026-12-27
- **Deciders:** NCode Group

## Context

The library's documents, under `docs/`, describe its architecture for a reader who already knows what a lease or an
election is. A reader who is choosing a library needs more: why coordination is needed at all, which primitive answers
which question, which provider fits the servers a cluster already runs, and code to start from. NCode Group's other
product repositories, such as NCodeGroup/LiveCollections, answer those questions on a documentation site built by the
shared toolchain in NCodeGroup/docs.

## Decision

The NCodeGroup/docs toolchain builds the site from `docs/site/`, and GitHub Pages serves it at
`https://coordination.ncode.io/`. `.github/workflows/docs.yml` builds it on each pull request and deploys it from the
default branch, with the toolchain pinned by commit.

- The host rule: the package ID without `NCode.`, lowercased, each `.` written `-`, one DNS label under `ncode.io`,
  applied to `NCode.Coordination`.
- `site.url` in `docs/site/site.config.json` is `https://coordination.ncode.io`, which makes the site each package's
  project page ([ADR-0152](project-template/0152-a-packages-project-page-is-its-documentation-site.md)).
- The landing page opens with why the library is needed and where it is useful, before its first link.
- Every primitive has a guide in `guides/` and an example in `examples/`, and every provider has a page in `providers/`,
  beside one page that compares them.
- Every C# sample is a region of a test in `tests/NCode.Coordination.Site.Tests`, so `dotnet test` compiles and runs
  it. The project is named for the site, the thing it tests, since no project under `src/` holds it.

## Options considered

- The documents under `docs/` alone. Rejected: they explain how the library works, not when to use each part, and
  nothing compiles their code.
- One page that lists every primitive. Rejected: fourteen descriptions, samples and pitfalls on one page are hard to
  find and to link.
- Samples written in the pages. Rejected: nothing compiles them, so they stop matching the API unnoticed.
- A site at `coordination.ncode.io` with a guide and an example for each primitive (chosen).

## Consequences

- The DNS record `coordination.ncode.io CNAME ncodegroup.github.io` and the Pages custom domain, with HTTPS enforced,
  are a maintainer's one-time setup.
- `README.md` links the site by its absolute URL.
- A primitive or a provider added to the library brings its pages in the same change.
- The build needs a `<summary>` on each public member of the packages the API reference covers, and fails on a `cref`
  it can't resolve.

## References

- [ADR-0152](project-template/0152-a-packages-project-page-is-its-documentation-site.md): A package's project page is
  its documentation site, else its repository
- [NCodeGroup/docs](https://github.com/NCodeGroup/docs): the shared toolchain, its page contract and its one-time setup
