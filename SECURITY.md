# Security Policy

## Report a Vulnerability

Report a vulnerability in NCode.Coordination privately. Never put it in a public issue, pull request or discussion: that tells attackers about it before a fix exists.

On the repository's **Security** tab, choose **Report a vulnerability**. The report reaches the maintainers only, and the fix is discussed in a private security advisory until it is released. If the tab has no such button, open an issue that asks for a private contact, and leave out every detail of the vulnerability.

Include:

- what is affected: the package and its version, and the file, endpoint or feature;
- how to reproduce it, as steps or a proof of concept;
- what it lets an attacker do;
- any fix or mitigation you know of, and how you'd like to be credited.

## What to Expect

- An acknowledgement of the report within 14 days, then whether it is confirmed.
- A fix developed in private and released as soon as it is ready, with an entry under `### Security` in the changelog.
- Disclosure coordinated with you: the security advisory is published once the fix is released. Keep the details private until then.
- Credit for the report in the advisory, unless you'd rather not be named.

## Supported Versions

From 1.0.0, security fixes ship as a patch of each supported version, and a supported version is one of these:

| Version | Security fixes | Until |
| --- | --- | --- |
| The latest minor of the current major, such as 2.3.x while 2.3 is the newest minor | Yes | A newer minor of the same major replaces it, or a newer major replaces the major |
| The latest minor of the previous major, such as 1.9.x once 2.0.0 is released | Yes | 12 months after the first release of the next major |
| Every older version | No | |

- A fix for a vulnerability also reaches the older supported major when the vulnerability affects it.
- A bug that isn't a vulnerability is fixed in the latest minor of the current major only.
- A version that stops being supported keeps its packages on nuget.org. Move to a supported version to get fixes.
- A public contract is removed only in a new major version, after a deprecation, as [GOVERNANCE.md](GOVERNANCE.md) says.

Before 1.0.0, only the latest release gets fixes.

## Verify a Package

The packages are built in CI from a tagged commit of this repository, deterministically and with Source Link. Once the one-time setup that `.github/workflows/publish.yml` describes in its header is done, they reach nuget.org only through that workflow, which publishes them from a published GitHub release through nuget.org trusted publishing: no long-lived API key exists, and each package's version is its release's tag.

- Each package's PDB maps every source file to its commit in this repository, and its symbol package (`.snupkg`) is on the nuget.org symbol server. With Source Link and the nuget.org symbol server turned on in your debugger, you step into the exact source a package was built from. NuGet Package Explorer shows whether a package's Source Link and deterministic build are valid.
- nuget.org signs every package it accepts: `dotnet nuget verify --all <package>.nupkg` checks that signature.
- Each release carries build provenance: `gh attestation verify <package>.nupkg --repo OWNER/REPO` checks that a package was built by this repository's workflows from the tagged commit. Replace OWNER/REPO with this repository's path.

## Verify a Release

While the repository is public, the Tag and publish release workflow signs each release tag with [gitsign](https://github.com/sigstore/gitsign), through Sigstore's keyless signing, so no signing key exists to leak. With gitsign installed, check a tag in a clone of the repository, replacing OWNER/REPO with its path:

```shell
gitsign verify-tag --certificate-identity https://github.com/OWNER/REPO/.github/workflows/tag-release.yml@refs/heads/main --certificate-oidc-issuer https://token.actions.githubusercontent.com <tag>
```

## Scope

In scope: the code, build and CI configuration in this repository and the packages built from it, including a vulnerability that comes from how NCode.Coordination uses a dependency.

Out of scope: a vulnerability in a dependency itself. Report it to that project. Once it publishes a fix, an issue or pull request here that moves to the fixed version is welcome, though Dependabot usually proposes it first.
