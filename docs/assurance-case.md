# Assurance Case

This page states NCode.Coordination's security requirements, the threats it considers, and why
the design and the way it is built meet them. [architecture.md](architecture.md) describes the components;
[README.md](../README.md) is the user-facing summary.

## Security Requirements

[//]: # "Maintainers: list what the project is expected to do as R1, R2, ..., and what users must not rely on."

NCode.Coordination meets these requirements wherever a provider declares the guarantees they rest on;
[the design](designs/coordination.md#security-analysis) names the threats they answer.

- **R1. Guards fail closed.** An occurrence, a lease or a claim never reports success when its provider can't answer:
  the operation throws a `CoordinationException`
  ([failures](architecture/operations.md#failures),
  [occurrences](architecture/records-and-state.md#occurrences),
  [ADR-1015](decisions/1015-occurrences-fail-closed-windows-align-to-the-epoch-and-notifications-number-each-topics-messages.md)).
- **R2. A feature runs only on a provider that declares what it requires.** The host's start fails, listing every unmet
  requirement a feature declared, before any hosted service starts, and each provider's probe fails the start when its
  server is another vendor or an older version, or lacks a setting the probe checks that a declared guarantee needs
  ([requirements](architecture/guarantees.md#requirements),
  [starting the host](architecture/composition.md#starting-the-host),
  [probes](architecture/providers.md#profiles-and-probes),
  [ADR-1002](decisions/1002-primitives-declare-guarantees-and-the-composition-refuses-a-requirement-no-provider-meets.md),
  [ADR-1016](decisions/1016-a-host-binds-providers-by-primitive-and-keyspace-and-its-start-fails-on-every-requirement-a-binding-cannot-keep.md)).
- **R3. Every grant is fenced.** Each grant of a lease, a semaphore slot or a leadership carries a fencing token greater
  than every earlier grant's of its resource, or of its slot for a semaphore, and never reset, and an owner token that
  alone renews and releases it
  ([grants](architecture/sessions-and-ownership.md#grants-owner-tokens-and-fencing-tokens),
  [ADR-1013](decisions/1013-ownership-is-granted-with-a-fencing-token-and-an-owner-token-and-bound-to-a-session-or-a-time-to-live.md)).
- **R4. A holder's deadline passes before its grant lapses.** A `HolderDeadline` begins before the request that grants
  or renews the ownership and ends a drift allowance before the time to live; the hosting cancels its session's `Ended`
  token at that deadline, for its features to stop using their grants, and a session's close or expiry ends what is
  bound to it
  ([the holder's deadline](architecture/expiry-and-time.md#the-holders-deadline),
  [a node's session](architecture/sessions-and-ownership.md#a-nodes-session),
  [ADR-1018](decisions/1018-a-holders-local-deadline-starts-before-its-request-and-ends-an-allowance-for-drift-before-the-time-to-live.md),
  [ADR-1021](decisions/1021-a-host-holds-one-session-for-its-lifetime-joins-its-membership-with-it-and-closes-it-as-it-stops.md)).
- **R5. Keys and values never become commands.** State is addressed by typed keys under a keyspace, never by text a
  caller concatenates; RESP scripts and PostgreSQL statements are constant text shipped in the provider's assembly, with
  every variable part an argument or a parameter, except the PostgreSQL schema's name, which is validated and quoted
  once as the provider starts
  ([keys](architecture/keys-and-keyspaces.md#keys),
  [ADR-1023](decisions/1023-the-resp-provider-runs-each-operation-as-one-command-or-one-lua-script-and-never-as-a-client-side-transaction.md),
  [ADR-1024](decisions/1024-the-resp-provider-keeps-each-keyspace-in-one-cluster-slot-with-its-revision-beside-it.md),
  [ADR-1032](decisions/1032-the-postgresql-provider-runs-each-operation-as-one-statement-or-one-short-transaction-of-constant-sql.md)).
- **R6. Inputs are bounded.** Every argument is validated before anything is sent, every size is bounded by
  `CoordinationLimits` and by the limits of keys and of a time to live, and a failure says whether the operation may
  have taken effect
  ([failures](architecture/operations.md#failures),
  [limits](architecture/operations.md#limits),
  [ADR-1011](decisions/1011-an-operation-returns-its-outcome-and-throws-a-coded-failure-that-says-whether-it-may-have-taken-effect.md)).
- **R7. A missed signal is never silent.** A subscriber or watcher that may have missed a notification or a change is
  told to resync, under `delivery.at-most-once-with-gap-detection`, which every built provider declares
  ([resyncs](architecture/notifications-and-watches.md#resyncs),
  [ADR-1005](decisions/1005-notifications-carry-a-sequence-and-tell-a-subscriber-to-resync-and-the-product-brokers-no-messages.md)).
- **R8. Telemetry and log messages name no tenant or secret.** Traces and metrics record no key, segment, value,
  payload or exception message, and no message of the providers' log entries carries a keyspace, key, topic or
  connection string. Each entry carries the exception it caught, whose message is the provider's or its driver's and can
  name a key or a server, so a host that logs exceptions decides where that text goes
  ([routed services](architecture/composition.md#routed-services),
  [writing a provider](architecture/providers.md#writing-a-provider),
  [ADR-1035](decisions/1035-the-providers-log-every-failure-their-background-work-catches-with-event-ids-of-their-own.md)).
- **R9. Traffic to a server on another machine is encrypted.** The RESP, PostgreSQL, etcd and Consul providers fail the
  host's start when their connection doesn't use TLS, `ssl=true` for RESP, an `SSL Mode` of `Require`, `VerifyCA` or
  `VerifyFull` for PostgreSQL, an `https` endpoint for etcd and an `https` address for Consul, unless every endpoint it
  names is `localhost`, an address in 127.0.0.0/8, `::1` or, for RESP and PostgreSQL, a Unix-domain socket, or the host
  sets `AllowUnencryptedConnections`; a connection the RESP provider opens is checked before it connects, the
  PostgreSQL probe checks before it opens one, and the etcd and Consul providers check before they send a request. The
  host's client settings choose how the server's certificate is checked, and a server that refuses the provider's
  credentials fails the call as `access-denied` ([failures](architecture/operations.md#failures),
  [RESP connections](../src/NCode.Coordination.Resp/README.md#adding-it),
  [PostgreSQL connections](../src/NCode.Coordination.PostgreSql/README.md#connections),
  [etcd endpoints](../src/NCode.Coordination.Etcd/README.md#adding-it),
  [Consul address](../src/NCode.Coordination.Consul/README.md#adding-it),
  [ADR-1054](decisions/1054-a-provider-refuses-a-connection-without-tls-unless-its-endpoints-are-local-or-the-host-allows-it.md)).

Users must not rely on the product for:

- **Encrypting stored data.** Values and payloads are stored as given, so a caller encrypts what must stay unreadable;
  key names and sizes stay visible to the server ([records](architecture/records-and-state.md#records)).
- **Authorizing callers.** An owner token identifies a holder and is not a credential, and any client holding the
  server's credentials can read or change the state, so isolating tenants on one server rests on its credentials and
  access control ([keys](architecture/keys-and-keyspaces.md#routing-and-scale)).
- **Fencing a resource that doesn't check.** A fencing token protects only a resource that compares each write's token
  with the greatest it has seen
  ([grants](architecture/sessions-and-ownership.md#grants-owner-tokens-and-fencing-tokens)).
- **Writes past failover.** The RESP and PostgreSQL providers declare `consistency.linearizable-until-failover`, so a
  failover can lose acknowledged occurrences, counts and grants, and a later grant can carry a lost grant's fencing
  token. Only the etcd provider's `etcd-cluster` profile and the Consul provider's `consul-cluster` profile declare
  `consistency.linearizable-across-failover`, which their fault runs check across a failover and a restart of the
  leader ([what the providers declare](architecture/guarantees.md#what-the-providers-declare),
  [ADR-1055](decisions/1055-the-etcd-providers-runs-pause-and-restart-the-leader-of-clusters-of-their-own-and-its-profiles-declarations-stand.md),
  [ADR-1058](decisions/1058-the-consul-providers-runs-drop-their-own-connections-and-fail-over-and-restart-clusters-of-their-own-and-its-profiles-declarations-stand.md)).
- **The in-process provider across processes.** It keeps `consistency.linearizable-within-process` only.

## Threat Model

[//]: # "Maintainers: add a table (Threat, In scope, Countered by) and state the trust boundary."

**Trust boundary.** The boundary is the host process. Inside it the application, the NCode.Coordination packages and
the protocol clients they use, StackExchange.Redis and Npgsql, are trusted, and the library authorizes no caller. The
network to the coordination server is outside it and is crossed with the TLS R9 requires to another machine and the
credentials the host configures. The server and its operator are trusted to keep what they acknowledge and what the
provider's profile declares, which the probe checks, as far as it can see, as the host starts
([probes](architecture/providers.md#profiles-and-probes)), and no further. Every other client of the server is outside
the boundary, kept out by the server's credentials and access control.

The threats come from [the design's Security Analysis](designs/coordination.md#security-analysis) and
[Failure Modes](designs/coordination.md#failure-modes).

| Threat | In scope | Countered by |
| --- | --- | --- |
| A one-time value, such as a token id or a nonce, is accepted twice | Yes | R1 and R2; the value expires with the token it guards. Loss within the bound the provider declares, on failover, remains, accepted by the feature that chose it. |
| A paused node writes after its lease passed to another | Yes | R4 tells a holder that keeps its deadline when it is late, and R3's fencing token refuses one that doesn't, at a resource that checks it. |
| A tenant reads or overwrites another's state on a shared server | Yes | R5's typed keys, with the tenant as a segment; credentials scoped by the operator. A client holding the same credentials remains a risk. |
| Coordination traffic is read or altered on the network | Yes | R9, and the server's credentials in the host's connection settings. A connection configured without TLS, by the option or to a loopback endpoint, remains a risk, as does one whose settings don't check the server's certificate. |
| Coordination state or telemetry discloses a secret or a tenant | Yes | R8, and values the caller encrypts; key names and sizes remain visible to the server, and the message of an exception a host logs can name a key. |
| A crafted key, value or name changes a server command | Yes | R5; the PostgreSQL schema name is validated and quoted once, as the provider starts ([ADR-1032](decisions/1032-the-postgresql-provider-runs-each-operation-as-one-statement-or-one-short-transaction-of-constant-sql.md)). |
| Oversized requests exhaust the server or the process | Yes | R6. The number and rate of calls remain the host's to limit. |
| A subscriber misses a change, such as a revoked setting, and keeps acting on stale state | Yes | R7. |
| A feature is bound to a provider or a server that can't keep the guarantee it relies on | Yes | R2. |
| The provider is unreachable | Yes | R1; the readiness check `AddCoordinationCheck` reports the host not ready while it holds no session ([a node's session](architecture/sessions-and-ownership.md#a-nodes-session)). |
| The coordination server, its replicas or its operator act maliciously | No | Trusted, inside what the probe checks. |
| Code in the host process misuses the library | No | The host process is trusted. |
| A dependency or a released package is tampered with | Yes | The pinned, reviewed dependencies and the release integrity in [Evidence](#evidence). |

## Secure Design Principles Applied

[//]: # "Maintainers: say how the design applies economy of mechanism, fail-safe defaults, complete mediation, least
privilege and open design."

- **Economy of mechanism.** Each operation is one atomic server step: one command or one Lua script on RESP
  ([ADR-1023](decisions/1023-the-resp-provider-runs-each-operation-as-one-command-or-one-lua-script-and-never-as-a-client-side-transaction.md)),
  one statement or one short transaction of constant SQL on PostgreSQL
  ([ADR-1032](decisions/1032-the-postgresql-provider-runs-each-operation-as-one-statement-or-one-short-transaction-of-constant-sql.md)).
  The recipes use only the primitives' contracts
  ([ADR-1020](decisions/1020-recipes-use-only-the-primitives-contracts-declare-the-guarantees-they-rely-on-and-wait-on-releases-and-watches.md)),
  and the core depends only on the `Microsoft.Extensions` abstractions and `System.Threading.RateLimiting`
  ([packages](designs/coordination.md#packages)).
- **Fail-safe defaults.** Guards fail closed (R1). A primitive a declaration doesn't list is unsupported
  ([declarations](architecture/guarantees.md#how-a-declaration-applies)), a provider refuses an extension it doesn't
  know as `unsupported` instead of ignoring it
  ([options](architecture/operations.md#options-and-extensions)), a guarantee name nothing defines fails the start, and
  the hosting refuses options that aren't valid
  ([a node's session](architecture/sessions-and-ownership.md#a-nodes-session)).
- **Complete mediation.** Every operation goes through its primitive's one registered service, which resolves the
  binding for the key's keyspace; a provider exposes its implementations only to the composition
  ([routed services](architecture/composition.md#routed-services)). Every requirement and every probe is checked before
  any hosted service starts (R2), and every argument before anything is sent (R6).
- **Least privilege.** The PostgreSQL provider needs no superuser role, and its probe refuses a role that lacks a
  privilege it needs. With `ApplyMigrations` on, the default, the role creates its schema or owns it; with
  `ApplyMigrations` off and the host applying the migrations, it needs only `USAGE` on its schema and `SELECT`,
  `INSERT`, `UPDATE` and `DELETE` on its tables
  ([the role](../src/NCode.Coordination.PostgreSql/README.md#the-role)). The RESP provider's user needs only Lua
  scripts and the commands the provider sends, which its probe checks
  ([profiles](../src/NCode.Coordination.Resp/README.md#profiles)).
- **Open design.** The design, every decision record, the conformance kit and this page are public, and security rests
  on the server's credentials, TLS and fencing tokens compared at the resource, never on a secret mechanism; anyone can
  verify a provider's declarations with the kit
  ([proving a provider](architecture/providers.md#proving-a-provider),
  [ADR-1006](decisions/1006-every-provider-passes-one-conformance-kit-that-checks-recorded-histories-against-each-guarantee.md)).

## Common Weaknesses Countered

[//]: # "Maintainers: list the CWE ids the design counters, each with the requirement that counters it."

| CWE | Weakness | Countered by |
| --- | --- | --- |
| [CWE-636](https://cwe.mitre.org/data/definitions/636.html) | Not Failing Securely | R1 |
| [CWE-294](https://cwe.mitre.org/data/definitions/294.html) | Authentication Bypass by Capture-replay | R1 and R2 |
| [CWE-367](https://cwe.mitre.org/data/definitions/367.html) | Time-of-check Time-of-use (TOCTOU) Race Condition | R3 and R4 |
| [CWE-362](https://cwe.mitre.org/data/definitions/362.html) | Concurrent Execution using Shared Resource with Improper Synchronization | R2 and R3 |
| [CWE-89](https://cwe.mitre.org/data/definitions/89.html) | Improper Neutralization of Special Elements used in an SQL Command | R5 |
| [CWE-943](https://cwe.mitre.org/data/definitions/943.html) | Improper Neutralization of Special Elements in Data Query Logic | R5 |
| [CWE-20](https://cwe.mitre.org/data/definitions/20.html) | Improper Input Validation | R6 |
| [CWE-770](https://cwe.mitre.org/data/definitions/770.html) | Allocation of Resources Without Limits or Throttling | R6 |
| [CWE-532](https://cwe.mitre.org/data/definitions/532.html) | Insertion of Sensitive Information into Log File | R8 |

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
  a new version ([ADR-0009](decisions/project-template/0009-new-dependency-versions-wait-a-cooldown.md)). Dependabot
  proposes the updates. Central package management keeps one version of each package
  ([ADR-0101](decisions/project-template/0101-central-package-management.md)).
- **Release integrity:** packages are deterministic and source-linked
  ([ADR-0130](decisions/project-template/0130-source-link-and-symbol-packages.md)).
  `publish.yml` builds them from a tagged commit the default branch or a protected release line holds
  ([ADR-0074](decisions/project-template/0074-images-publish-from-protected-release-lines-and-only-where-releases-publish-and-their-check-caches-layers.md))
  and pushes them through nuget.org trusted publishing with no stored key, from the `nuget` environment, which takes
  release tags only
  ([ADR-0135](decisions/project-template/0135-packages-are-published-from-a-github-release-through-trusted-publishing.md),
  [ADR-0137](decisions/project-template/0137-the-release-workflow-starts-package-publishing.md)), and each release
  carries signed provenance and an SBOM ([ADR-0139](decisions/project-template/0139-releases-carry-build-provenance.md),
  [ADR-0151](decisions/project-template/0151-release-follow-ups-are-jobs-publish-calls.md)).
  [SECURITY.md](../SECURITY.md#verify-a-package) says how to verify a package.
- **Response:** [SECURITY.md](../SECURITY.md) defines private reporting, coordinated disclosure and credit.

## Security Reviews

[//]: # "Maintainers: record each security review, newest first: its date, who did it, what it covered (the security
requirements and the trust boundary above) and what it found. The OpenSSF Best Practices gold level asks for one in
the last five years."

None recorded yet.
