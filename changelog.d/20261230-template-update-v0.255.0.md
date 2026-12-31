### Changed

- The repository takes project-template v0.255.0: `.githooks/commit-msg` checks each commit's first line as Conventional Commits, `AGENTS.md` sets `pr-format: AGENTS.md#Pull requests` so a pull request's title follows the same rule and CI checks the size of the instruction files ([ADR-0978](docs/decisions/project-template/0978-commit-subjects-and-pull-request-titles-follow-conventional-commits.md), [ADR-0976](docs/decisions/project-template/0976-an-instruction-file-loads-with-the-files-its-rules-govern-within-a-size-limit.md)).
