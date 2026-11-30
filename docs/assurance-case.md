# Assurance Case

This page states NCode.Coordination's security requirements, the threats it considers, and why the design and the way it
is built meet them. [architecture.md](architecture.md) describes the components; [README.md](../README.md) is the
user-facing summary.

## Security Requirements

[//]: # "Maintainers: list what the project is expected to do as R1, R2, ..., and what users must not rely on."

NCode.Coordination meets these requirements wherever a provider declares the guarantees they rest on;
[the design](designs/coordination.md#security-analysis) names the threats they answer.

- **R1. Guards fail closed.** An occurrence, a lease or a claim never reports success when its provider can't answer:
  the operation throws a `CoordinationException`
  ([failures](architecture/operations.md#failures),
  [occurrences](architecture/records-and-state.md#occurrences),
  [ADR-1015](decisions/1015-occurrences-fail-closed-windows-align-to-the-epoch-and-notifications-number-each-topics-messages.md)).
- **R2. A feature runs only on a provider that keeps what it requires.** The host's start fails, listing every unmet
  requirement, before any hosted service starts, and each provider's probe fails the start when its server doesn't keep
  what the provider declares
  ([requirements](architecture/guarantees.md#requirements),
  [starting the host](architecture/composition.md#starting-the-host),
  [probes](architecture/providers.md#profiles-and-probes),
  [ADR-1002](decisions/1002-primitives-declare-guarantees-and-the-composition-refuses-a-requirement-no-provider-meets.md),
  [ADR-1016](decisions/1016-a-host-binds-providers-by-primitive-and-keyspace-and-its-start-fails-on-every-requirement-a-binding-cannot-keep.md)).
- **R3. Every grant is fenced.** Each grant of a lease, a semaphore slot or a leadership carries a fencing token greater
  than every earlier grant's of its resource and never reset, and an owner token that alone renews and releases it
  ([grants](architecture/sessions-and-ownership.md#grants-owner-tokens-and-fencing-tokens),
  [ADR-1013](decisions/1013-ownership-is-granted-with-a-fencing-token-and-an-owner-token-and-bound-to-a-session-or-a-time-to-live.md)).
- **R4. A holder stops before its grant lapses.** Its local deadline begins before its request and ends a drift
  allowance before the time to live, and the host's session ends what is bound to it when it closes or expires
  ([the holder's deadline](architecture/expiry-and-time.md#the-holders-deadline),
  [a node's session](architecture/sessions-and-ownership.md#a-nodes-session),
  [ADR-1018](decisions/1018-a-holders-local-deadline-starts-before-its-request-and-ends-an-allowance-for-drift-before-the-time-to-live.md),
  [ADR-1021](decisions/1021-a-host-holds-one-session-for-its-lifetime-joins-its-membership-with-it-and-closes-it-as-it-stops.md)).
- **R5. Keys and values never become commands.** State is addressed by typed keys under a keyspace, never by text a
  caller concatenates; RESP scripts and PostgreSQL statements are constant text shipped in the provider's assembly, with
  every variable part an argument or a parameter
  ([keys](architecture/keys-and-keyspaces.md#keys),
  [ADR-1023](decisions/1023-the-resp-provider-runs-each-operation-as-one-command-or-one-lua-script-and-never-as-a-client-side-transaction.md),
  [ADR-1024](decisions/1024-the-resp-provider-keeps-each-keyspace-in-one-cluster-slot-with-its-revision-beside-it.md),
  [ADR-1032](decisions/1032-the-postgresql-provider-runs-each-operation-as-one-statement-or-one-short-transaction-of-constant-sql.md)).
- **R6. Inputs are bounded.** Every argument is validated before anything is sent, every size is held to
  `CoordinationLimits`, and a failure says whether the operation may have taken effect
  ([failures](architecture/operations.md#failures),
  [limits](architecture/operations.md#limits),
  [ADR-1011](decisions/1011-an-operation-returns-its-outcome-and-throws-a-coded-failure-that-says-whether-it-may-have-taken-effect.md)).
- **R7. A missed signal is never silent.** A subscriber or watcher that may have missed a notification or a change is
  told to resync, under `delivery.at-most-once-with-gap-detection`, which every built provider declares
  ([resyncs](architecture/notifications-and-watches.md#resyncs),
  [ADR-1005](decisions/1005-notifications-carry-a-sequence-and-tell-a-subscriber-to-resync-and-the-product-brokers-no-messages.md)).
- **R8. Telemetry and logs name no tenant or secret.** Traces and metrics record no key, segment, value, payload or
  exception message, and the providers' log entries carry no keyspace, key, topic or connection string
  ([routed services](architecture/composition.md#routed-services),
  [writing a provider](architecture/providers.md#writing-a-provider),
  [ADR-1035](decisions/1035-the-providers-log-every-failure-their-background-work-catches-with-event-ids-of-their-own.md)).

Users must not rely on the product for:

- **Encrypting stored data.** Values and payloads are stored as given, so a caller encrypts what must stay unreadable;
  key names and sizes stay visible to the server ([records](architecture/records-and-state.md#records)).
- **Transport security.** Each provider connects with the settings the host gives StackExchange.Redis or Npgsql and
  refuses no connection that lacks TLS; the host turns TLS and certificate checks on, as `ssl=true` and
  `SSL Mode=VerifyFull` do in the [composition](architecture/composition.md#the-builder) example. A server that refuses
  the provider's credentials fails as `access-denied`
  ([failures](architecture/operations.md#failures)).
- **Authorizing callers.** An owner token identifies a holder and is not a credential, and any client holding the
  server's credentials can read or change the state, so isolating tenants on one server rests on its credentials and
  access control ([keys](architecture/keys-and-keyspaces.md#routing-and-scale)).
- **Fencing a resource that doesn't check.** A fencing token protects only a resource that compares each write's token
  with the greatest it has seen
  ([grants](architecture/sessions-and-ownership.md#grants-owner-tokens-and-fencing-tokens)).
- **Writes past failover.** The RESP and PostgreSQL providers declare `consistency.linearizable-until-failover`, and
  no built provider declares `consistency.linearizable-across-failover`, so a failover can lose acknowledged
  occurrences, counts and grants, and a later grant can carry a lost grant's fencing token
  ([what the providers declare](architecture/guarantees.md#what-the-providers-declare)).
- **The in-process provider across processes.** It keeps `consistency.linearizable-within-process` only.

## Threat Model

[//]: # "Maintainers: add a table (Threat, In scope, Countered by) and state the trust boundary."

Not written yet.

## Secure Design Principles Applied

[//]: # "Maintainers: say how the design applies economy of mechanism, fail-safe defaults, complete mediation, least
privilege and open design."

Not written yet.

## Common Weaknesses Countered

[//]: # "Maintainers: list the CWE ids the design counters, each with the requirement that counters it."

Not written yet.

## Evidence

[//]: # "Maintainers: add the tests and the coverage the project keeps."

- **Gate:** `./build/dod.ps1` builds in Release with warnings as errors
  ([ADR-0100](decisions/project-template/0100-warnings-are-errors-in-every-project.md)), runs the analyzers and the
  banned-API list in `build/BannedSymbols.txt`
  ([ADR-0102](decisions/project-template/0102-disallowed-apis-are-banned-at-build-time.md)), and runs the tests; CI runs
  the commands on every pull request.
- **Static analysis:** with `.github/workflows/codeql.yml`, which runs CodeQL on every pull request, a fork's too, or
  else CodeQL's default setup configured and analyzing at least one language, the repository ruleset blocks a pull
  request that adds a CodeQL alert at warning level or above, or a security alert of any severity
  ([ADR-0005](decisions/project-template/0005-the-default-branch-accepts-changes-only-through-pull-requests.md),
  [ADR-0030](decisions/project-template/0030-the-code-scanning-rule-is-added-only-where-codeql-analyzes-a-language.md),
  [ADR-0044](decisions/project-template/0044-a-fork-pull-request-merges-without-a-bypass.md)).
- **Review:** every change reaches the default branch through a pull request with passing CI and every conversation
  resolved, and the ruleset refuses force pushes and deletion
  ([ADR-0005](decisions/project-template/0005-the-default-branch-accepts-changes-only-through-pull-requests.md),
  [ADR-0014](decisions/project-template/0014-every-pull-request-discussion-is-remediated-and-replied-to-before-it-merges.md)).
  NCode Review reviews each pull request and approves a clean one.
- **Dependencies:** pinned, and moved by reviewed updates
  ([ADR-0008](decisions/project-template/0008-external-inputs-are-pinned-and-kept-current.md)) that wait three days for
  a new version ([ADR-0009](decisions/project-template/0009-new-dependency-versions-wait-a-cooldown.md)). Dependabot proposes the updates. Central package management keeps one version of each package
  ([ADR-0101](decisions/project-template/0101-central-package-management.md)).
- **Release integrity:** packages are deterministic and source-linked
  ([ADR-0130](decisions/project-template/0130-source-link-and-symbol-packages.md)). `publish.yml` builds them from a tagged commit the default branch holds and pushes them through
  nuget.org trusted publishing with no stored key, after a maintainer approves
  ([ADR-0135](decisions/project-template/0135-packages-are-published-from-a-github-release-through-trusted-publishing.md),
  [ADR-0137](decisions/project-template/0137-the-release-workflow-starts-package-publishing.md)), and each release
  carries signed provenance and an SBOM ([ADR-0139](decisions/project-template/0139-releases-carry-build-provenance.md),
  [ADR-0151](decisions/project-template/0151-release-follow-ups-are-jobs-publish-calls.md)). [SECURITY.md](../SECURITY.md#verify-a-package) says how to verify a package.
- **Response:** [SECURITY.md](../SECURITY.md) defines private reporting, coordinated disclosure and credit.

## Security Reviews

[//]: # "Maintainers: record each security review, newest first: its date, who did it, what it covered (the security requirements and the trust boundary above) and what it found. The OpenSSF Best Practices gold level asks for one in the last five years."

None recorded yet.
