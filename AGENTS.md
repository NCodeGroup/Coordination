# NCode.Coordination

Coordination for the nodes of a cluster: sessions, leases, records, counters and notifications over interchangeable providers with declared guarantees.

Instructions for every coding agent in this repository. This file is an index: read each file it lists, in order, then the sections below. Where the project's instructions differ from the template's, the project's win. Claude Code reads this file through `CLAUDE.md` and imports each `@` file. GitHub Copilot reads it directly and loads every `.github/instructions/*.instructions.md` file on its own.

This file belongs to the project: template updates never change it. Keep it under 200 lines; put anything longer in a listed file.

## Outside Contributions

For an agent working for someone without write access to this repository. First read the contribution policy at the top of [CONTRIBUTING.md](CONTRIBUTING.md); it is `curated`. Code is by invitation: open no pull request unless a maintainer asked for it on its issue, and post no comment that only claims an issue. A person may file an issue in their own words.

## Instructions

- @.github/instructions/project-template.instructions.md — the plan-then-execute workflow and base conventions, from the project template. Template updates replace it; never edit it. To change one of its rules, override it below or in a listed file.
- `.github/instructions/csharp.instructions.md` — C# conventions, from the project template; read it before editing `.cs` files.
- `.github/instructions/csharp-tests.instructions.md` — C# test conventions, from the project template; read it too before editing a test project's `.cs` files.
- `docs/decisions/` — this project's architecture decision records, and in `project-template/` the template's; read the ones a change touches before deciding otherwise.
- @ORIGINALITY.md — the hard requirement that no part of this product is a derivative work of another project, and the
  method that meets it. It binds every agent and every instruction an agent gives a subagent, workflow or other
  session: never fetch or open another project's source code, never port or translate another project's code, copy
  no file from another project, add only permissively licensed dependencies, and add what you read to
  `docs/provenance.md`.
- `docs/designs/coordination.md` — the product's design: its scope, primitives, guarantees, packages and phases; read
  it before planning any change.
- Project instruction files: add one line for each, `@<path> — what it covers`.

## Commands

Run from the repository root in PowerShell 7.

- Build: `dotnet build`
- Test: `dotnet test`
- Definition of Done: `./build/dod.ps1` (the full gate CI runs) or `./build/dod.ps1 -Fast` (Debug, no pack), and `dotnet csharpier format .` fixes its Format stage; it ends with `Definition of Done: PASSED`. Dot-source `./build/env.ps1`, the Landing section's prelude, first, with Docker running: the Coverage stage needs the RESP and PostgreSQL suites to run against servers in Docker, as CI runs them. Record a public API change with `./build/Update-PublicApi.ps1`
- License check, which CI runs in `.github/workflows/originality.yml` and `./build/dod.ps1` does not: `./build/Test-Licenses.ps1` after adding or changing a package
- Benchmark, on demand and never in the gate, with Docker running: `dotnet run -c Release --project benchmarks/NCode.Coordination.Resp.Benchmarks`; `docs/benchmarks/resp.md` records a run ([ADR-1044](docs/decisions/1044-a-providers-benchmark-is-a-load-harness-of-its-own-run-on-demand-against-servers-in-docker.md))

## Landing

How `/ship-plan` lands a reviewed plan. `integrate`: `pull-request` pushes the plan's branch and opens a pull request; `direct` pushes to the default branch. `release`: `none`; `tag` tags the plan's `Release:` version, or the next free one when another plan landed it first, and a plan has that line only when it changes something a release ships, such as the product's code, its package's readme or its build, so one that changes only site pages, CI, decision records, tests or repository docs lands with no tag and no release (ADR-0032 in `docs/decisions/project-template/`); when this project's releases ship something else, say what under `## Conventions`; `tag+release` also publishes a release from that version's section of `changelog`. On GitHub, `.github/workflows/tag-release.yml` tags and publishes it as the pull request merges, from the `Release:` line `/ship-plan` writes in its description or the changelog's newest section, and for a .NET library starts `.github/workflows/publish.yml`; `/ship-plan` run after the merge does only what that workflow didn't. `changelog`: the file every plan's last step writes, in the Keep a Changelog format, `CHANGELOG.md` by default. `pre-release`: `untracked` keeps the project pre-release until a version tag of 1.0.0 or later: nothing it released or stored has a reader that must keep working, so every text describes the product as it is, the changelog's `## [Unreleased]` is a catalog of what the product does that each plan edits in place, and a breaking change needs no deprecation or migration path, as ADR-0015 in `docs/decisions/project-template/` says; `tracked`, the default when the line is missing, tracks every change from the first release, for a project whose releases or stored data already have readers. `draft`: `no`, the default when the line is missing, which a template update never changes, so a project lands as it did; `yes` opens every pull request as a draft, as `/ship-plan draft` does, and a new project that runs NCode Review starts with it, since it reviews and approves a draft too, so marking it ready is the person's review; where NCode Review's approver is set up, which is where `.github/workflows/code-review.yml` passes `approve: true` and `approver-private-key` and the repository's `code-review` environment holds `NCODE_REVIEW_APPROVER_PRIVATE_KEY`, the NCode Review Approver submits that approval, and it meets the ruleset's required approval, of the last push, with one writer too; elsewhere NCode Review's own app approves, which counts for Scorecard but meets no required approval, which only someone with write access other than the author can give (ADR-0022, ADR-0034 and ADR-0036 in `docs/decisions/project-template/`); and `/run-issues` opens its pull requests as drafts either way. `follow-ups`: `issues` files a plan's follow-ups as issues in this repository; `<owner/repo>` files them in that repository; `none` files none, and `/ship-plan` lists them for you to record. `follow-up-label`: the label those issues get, `follow-up` by default; write a name with spaces as it is, such as `tech debt`. `gate`: `none`; a command, such as `./build/dod.ps1 -Fast`, that `/ship-plan`, `/run-issues`, `/address-feedback` and `/run-feedback` run from the repository root before each push, stopping when it exits non-zero or changes a file. `protect`: `none`; `hook` makes `.githooks/pre-push` refuse any push to the default branch, for a host that can't require pull requests, such as a private repository on GitHub Free. `pr-format`: `none`; `<file>#<heading>`, such as `AGENTS.md#Pull requests`, names the section that sets the title and description of the pull requests `/ship-plan` opens, which still end with their `Closes` lines. `review-bots`: the review bots, by login and separated by commas, whose findings `/run-issues`, `/address-feedback` and `/run-feedback` may fix, `ncode-review` by default, or `none`; `/run-issues` and `/run-feedback` judge every one of NCode Review's findings, whatever its severity, and fix each that holds, and a bot's finding alone never changes CI, the template, agent configuration, the build or the dependencies: `/address-feedback` and `/run-feedback` change them only when you approve it in their start question. `max-review-rounds`: `3`; after that many rounds of review feedback on a pull request, `/run-issues` and `/run-feedback` comment no further `/review`, so NCode Review isn't asked to review again, and still fix and answer every finding; they recommend the merge once every finding is fixed, declined or answered and the review of the last push they asked for is in. `board`: `none`; `<owner>/<number>`, such as `NCodeGroup/7`, names the GitHub Project whose Status columns, Backlog, Ready, In progress, In review and Done, show this project's stories, as ADR-0042 in `docs/decisions/project-template/` says: `/triage-issues` moves a ready story to Ready, a plan snapshot moves its issues to In progress, `/ship-plan` moves them to In review when it opens the pull request, and the board's own workflows move them to Done. The project template's `tools/kanban-board.mjs` sets a board up and prints this line. Each move needs the `gh` token's `project` scope, and a move that fails is reported and stops nothing. `planning`: `none`; `<owner/repo>`, such as `NCodeGroup/planning`, names the organization's private planning repository, which holds the epics that span repositories and the planning that isn't public, while this repository's stories are filed here as sub-issues of those epics, as ADR-0057 in `docs/decisions/project-template/` says; with `none`, this project's epics stay in this repository. `/decompose-issue <owner/repo>#<number>` splits an epic there into stories filed where their files are, and `.template/Get-PlanState.ps1` prints a value that is neither `none` nor a plain `<owner/repo>` as `planning=invalid`. `prelude`: `none`; one PowerShell command that sets up the shell the workflow's commands run in, such as `./build/env.ps1`, a script in the repository, or `nvs use 26`, to put a tool installed through a version manager on `PATH`. `/ship-plan`, `/run-issues`, `/address-feedback` and `/run-feedback` run it before the gate, and executors and coordinators before each Done-when command, dot-sourced in the same PowerShell; a plan names it under Context for the executor, so no step repeats it. When it fails, they stop and show its error. Write it on one line, without a leading `. ` or `& ` operator, a `#` comment, or `;`, `|`, `&`, `&&` or `||`; `.template/Get-PlanState.ps1` prints any other value as `prelude=invalid`, and `/ship-plan` stops on it. `/run-issues` runs only when the host requires pull requests into the default branch, or `protect` is `hook` and the hooks are enabled.

- integrate: pull-request
- release: tag+release
- changelog: CHANGELOG.md
- pre-release: untracked
- draft: yes
- follow-ups: issues
- follow-up-label: follow-up
- gate: ./build/dod.ps1 -Fast
- protect: none
- pr-format: none
- review-bots: ncode-review
- max-review-rounds: 3
- board: none
- planning: none
- prelude: ./build/env.ps1

## Conventions

- Each plan issue of a design phase is a GitHub sub-issue of the design's epic issue, [#4](https://github.com/NCodeGroup/Coordination/issues/4), so the epic's progress counter tracks it, and each "after #N" in the epic's checklist is a "blocked by" link on the issue. A phase with an epic of its own, such as [#35](https://github.com/NCodeGroup/Coordination/issues/35) for the etcd provider or [#77](https://github.com/NCodeGroup/Coordination/issues/77) for the Consul provider, files its stories as sub-issues of that epic instead, and the epic is itself a sub-issue of #4. Link them as they are filed: `gh api -X POST repos/NCodeGroup/Coordination/issues/<epic>/sub_issues -F sub_issue_id=<id>`, where `<epic>` is 4 or the phase's own epic, and `gh api -X POST repos/NCodeGroup/Coordination/issues/<n>/dependencies/blocked_by -F issue_id=<id>`, where `<id>` is the issue's id from `gh api repos/NCodeGroup/Coordination/issues/<number> --jq .id`, not its number.
- The contracts' value types are sealed record classes, not readonly record structs, which overrides the C# conventions' preference for a readonly record struct ([ADR-1010](docs/decisions/1010-vocabulary-values-are-sealed-record-classes-so-no-default-instance-skips-validation.md)).
- A provider's benchmark is a console project under `benchmarks/`, named `NCode.Coordination.<Provider>.Benchmarks`, in the solution and never packed, with its tests in `tests/NCode.Coordination.<Provider>.Benchmarks.Tests`: the one kind of project outside `src/` and `tests/` ([ADR-1044](docs/decisions/1044-a-providers-benchmark-is-a-load-harness-of-its-own-run-on-demand-against-servers-in-docker.md)).
