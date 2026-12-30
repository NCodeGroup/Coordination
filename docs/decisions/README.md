# Architecture Decision Records

How NCode.Coordination records its decisions: one short Markdown file per decision, kept in this folder and changed in
the same pull request as the code it explains.

## When to Write One

Write a record for a non-obvious choice that someone would otherwise question again: a design with real alternatives,
a trade-off that looks wrong without its reasons, or a departure from the project template. The conventions themselves
go in `AGENTS.md` or the instruction files it lists; a record explains why a convention is what it is.
`/analyze-decision` compares the options and writes one, in a worktree of its own, where it lands with the plan that
builds it. Work bigger than one plan starts as a design document in `docs/designs/`, from
[its template](../designs/_template.md), and each of its decisions becomes a record here when its phase lands.

## How to Write One

- Copy [0000-template.md](0000-template.md) to `NNNN-kebab-case-title.md`, starting from `1000`. Numbers below 1000
  are the project template's, in [project-template/](project-template/README.md), so an ADR number names one record
  across both folders. `.template/Test-AdrIndex.ps1` fails a new record numbered below 1000; records the project
  already had keep their numbers.
- Take a number no one else holds. Fetch first, then take the next number above both the highest record numbered 1000
  or more on `origin/<default branch>` and any record an open branch, pull request or worktree is writing. Check again
  after rebasing or merging the default branch, and when the number was taken meanwhile, renumber the file, its title,
  its index row and every link to it. Two records never share a number; `.template/Test-AdrIndex.ps1` fails when they
  do.
- Add the record to the index below, in the same change.

## Statuses

- `Proposed`: the decision is open.
- `Accepted`: the decision holds.
- `Deprecated`: the decision no longer applies, and nothing replaces it.
- `Superseded by NNNN`: a later record replaces it whole.

Never rewrite the decision of an accepted record; fixing a typo or a broken link is fine. A changed decision is a new
record, and the old record's status and index row say so. When the new record changes only part of the old one, the old
one stays `Accepted` with a note, "Accepted (amended by NNNN)", and the new one's index row says "(amends NNNN)". A
record amended again keeps each number in its note, in ascending order, such as "Accepted (amended by 0012 and 0015)",
and an index row whose record both amends one and is amended holds both notes, the amends first. The old record's text
is not edited beyond its status line. A record that one record replaces while another changes the rules it held, in the
same change, names both on its status line and index row, "Superseded by NNNN and MMMM", and drops its "(amended by
NNNN)" note: an earlier amendment stays recorded in the amending record's `Amends:` line and its index row.

## What a Record Is

A record is a decision the project made, not an authority. Where an external standard or current security practice
governs, it wins: a record that conflicts with one is superseded to align with it, never cited to justify the
deviation.

## Writing Rules

- Write every section in the present tense, so it reads the same a year later: what is, and why. Avoid words that
  date it, such as "now", "new", "currently", "previously", "originally", "we decided to change" or "the first
  version"; the history belongs in the commit log and in the records a record supersedes.
- Give a volatile fact (a price, a quota, a limit, a supported version) its source and the date it was read, and mark
  an estimate as an estimate.
- Name a pinned tool, package, action or template version by the file that pins it, such as a workflow or
  `.copier-answers.yml`, never by its version number, so a routine pin bump leaves the record true.
- Keep a record short, and link to the code, issues and records it depends on rather than restating them.

## The Template's Decisions

The project template's own decisions are in [project-template/](project-template/README.md). Template updates replace
that folder. To decide otherwise, write a record here that says "Supersedes: project-template ADR-NNNN" and list the
override in `AGENTS.md`.

## Index

One row per record of NCode.Coordination's own, numbered from 1000; an empty table means it has none. The template's
records are indexed in [project-template/](project-template/README.md).

| ADR | Decision | Status |
| --- | --- | --- |
| [1000](1000-ncode-coordination-is-a-general-coordination-library-for-the-nodes-of-a-cluster.md) | NCode.Coordination is a general coordination library for the nodes of a cluster | Proposed |
| [1001](1001-the-product-is-an-original-work-and-a-clean-room-method-keeps-it-free-of-derivative-work.md) | The product is an original work, and a clean-room method keeps it free of derivative work | Proposed (amended by 1009) |
| [1002](1002-primitives-declare-guarantees-and-the-composition-refuses-a-requirement-no-provider-meets.md) | Primitives declare guarantees, and the composition refuses a requirement no provider meets | Proposed |
| [1003](1003-providers-are-named-for-the-protocol-they-speak-and-carry-a-profile-per-vendor.md) | Providers are named for the protocol they speak and carry a profile per vendor | Proposed |
| [1004](1004-a-node-holds-a-session-that-binds-its-leases-and-membership-and-every-lease-grant-carries-a-fencing-token.md) | A node holds a session that binds its leases and membership, and every lease grant carries a fencing token | Proposed |
| [1005](1005-notifications-carry-a-sequence-and-tell-a-subscriber-to-resync-and-the-product-brokers-no-messages.md) | Notifications carry a sequence and tell a subscriber to resync, and the product brokers no messages | Proposed |
| [1006](1006-every-provider-passes-one-conformance-kit-that-checks-recorded-histories-against-each-guarantee.md) | Every provider passes one conformance kit that checks recorded histories against each guarantee | Proposed |
| [1007](1007-the-first-stable-release-carries-the-whole-model-proven-on-three-providers-and-by-its-first-consumer.md) | The first stable release carries the whole model, proven on three providers and by its first consumer | Proposed (amended by 1038, 1046, 1065 and 1068) |
| [1008](1008-expiry-is-a-duration-on-the-providers-declared-clock-and-an-instant-becomes-one-at-the-caller-with-an-allowance-for-skew.md) | Expiry is a duration on the provider's declared clock, and an instant becomes one at the caller with an allowance for skew | Proposed |
| [1009](1009-ci-checks-every-dependencys-license-and-no-snippet-scan-runs.md) | CI checks every dependency's license, and no snippet scan runs (amends 1001) | Proposed |
| [1010](1010-vocabulary-values-are-sealed-record-classes-so-no-default-instance-skips-validation.md) | Vocabulary values are sealed record classes, so no default instance skips validation | Proposed |
| [1011](1011-an-operation-returns-its-outcome-and-throws-a-coded-failure-that-says-whether-it-may-have-taken-effect.md) | An operation returns its outcome, and throws a coded failure that says whether it may have taken effect | Proposed |
| [1012](1012-each-primitive-is-an-interface-whose-operations-are-named-with-the-guarantee-dimensions-they-carry.md) | Each primitive is an interface whose operations are named with the guarantee dimensions they carry | Proposed (amended by 1048) |
| [1013](1013-ownership-is-granted-with-a-fencing-token-and-an-owner-token-and-bound-to-a-session-or-a-time-to-live.md) | Ownership is granted with a fencing token and an owner token, and bound to a session or a time to live | Proposed (amended by 1042) |
| [1014](1014-records-carry-a-keyspace-wide-revision-and-watches-and-transactions-are-written-in-it.md) | Records carry a keyspace-wide revision, and watches and transactions are written in it | Proposed |
| [1015](1015-occurrences-fail-closed-windows-align-to-the-epoch-and-notifications-number-each-topics-messages.md) | Occurrences fail closed, windows align to the epoch, and notifications number each topic's messages | Proposed |
| [1016](1016-a-host-binds-providers-by-primitive-and-keyspace-and-its-start-fails-on-every-requirement-a-binding-cannot-keep.md) | A host binds providers by primitive and keyspace, and its start fails on every requirement a binding cannot keep | Proposed (amended by 1020) |
| [1017](1017-the-conformance-kit-is-a-set-of-xunit-contract-classes-a-providers-tests-derive-from.md) | The conformance kit is a set of xUnit contract classes a provider's tests derive from | Proposed |
| [1018](1018-a-holders-local-deadline-starts-before-its-request-and-ends-an-allowance-for-drift-before-the-time-to-live.md) | A holder's local deadline starts before its request and ends an allowance for drift before the time to live | Proposed |
| [1019](1019-concurrent-runs-record-histories-and-a-checker-searches-each-keys-history-for-a-linearization.md) | Concurrent runs record histories, and a checker searches each key's history for a linearization | Proposed (amended by 1030) |
| [1020](1020-recipes-use-only-the-primitives-contracts-declare-the-guarantees-they-rely-on-and-wait-on-releases-and-watches.md) | Recipes use only the primitives' contracts, declare the guarantees they rely on, and wait on releases and watches (amends 1016) | Proposed |
| [1021](1021-a-host-holds-one-session-for-its-lifetime-joins-its-membership-with-it-and-closes-it-as-it-stops.md) | A host holds one session for its lifetime, joins its membership with it, and closes it as it stops | Proposed |
| [1022](1022-the-resp-provider-speaks-through-stackexchange-redis-and-can-share-the-hosts-connection.md) | The RESP provider speaks through StackExchange.Redis, and can share the host's connection | Proposed |
| [1023](1023-the-resp-provider-runs-each-operation-as-one-command-or-one-lua-script-and-never-as-a-client-side-transaction.md) | The RESP provider runs each operation as one command or one Lua script, and never as a client-side transaction | Proposed (amended by 1025, 1027) |
| [1024](1024-the-resp-provider-keeps-each-keyspace-in-one-cluster-slot-with-its-revision-beside-it.md) | The RESP provider keeps each keyspace in one cluster slot, with its revision beside it | Proposed |
| [1025](1025-resp-notifications-and-watches-are-numbered-in-the-writing-script-published-over-pubsub-and-resync-on-any-doubt.md) | RESP notifications and watches are numbered in the writing script, published over Pub/Sub, and resync on any doubt (amends 1023) | Proposed (amended by 1027, 1028, 1029, 1037) |
| [1026](1026-resp-counters-keep-counts-up-to-the-largest-integer-a-lua-number-holds-exactly.md) | RESP counters keep counts up to the largest integer a Lua number holds exactly | Proposed |
| [1027](1027-resp-records-live-in-one-table-per-keyspace-indexed-by-digests-of-their-segments.md) | RESP records live in one table per keyspace, indexed by digests of their segments (amends 1023, 1025) | Proposed (amended by 1028) |
| [1028](1028-resp-ownership-state-lives-in-fixed-keys-per-keyspace-bound-to-sessions-through-one-index.md) | RESP ownership state lives in fixed keys per keyspace, bound to sessions through one index (amends 1025, 1027) | Proposed (amended by 1029) |
| [1029](1029-resp-watches-read-each-written-record-from-the-table-and-membership-events-name-their-group.md) | RESP watches read each written record from the table, and membership events name their group (amends 1025, 1028) | Proposed (amended by 1037, 1045, 1052) |
| [1030](1030-the-resp-providers-runs-drop-its-own-connections-restart-and-fail-over-servers-of-their-own-and-repeat-every-suite-on-clusters.md) | The RESP provider's runs drop its own connections, restart and fail over servers of their own, and repeat every suite on clusters (amends 1019) | Proposed |
| [1031](1031-the-postgresql-provider-speaks-through-npgsql-and-can-share-the-hosts-data-source.md) | The PostgreSQL provider speaks through Npgsql, and can share the host's data source | Proposed |
| [1032](1032-the-postgresql-provider-runs-each-operation-as-one-statement-or-one-short-transaction-of-constant-sql.md) | The PostgreSQL provider runs each operation as one statement or one short transaction of constant SQL | Proposed |
| [1033](1033-postgresql-state-lives-in-tables-the-provider-migrates-shared-by-every-keyspace-with-each-keyspaces-revision-on-its-row.md) | PostgreSQL state lives in tables the provider migrates, shared by every keyspace, with each keyspace's revision on its row | Proposed |
| [1034](1034-postgresql-notifications-and-watches-are-numbered-in-the-writing-transaction-kept-in-a-bounded-log-and-woken-by-notify.md) | PostgreSQL notifications and watches are numbered in the writing transaction, kept in a bounded log and woken by NOTIFY | Proposed |
| [1035](1035-the-providers-log-every-failure-their-background-work-catches-with-event-ids-of-their-own.md) | The providers log every failure their background work catches, with event ids of their own | Proposed (amended by 1061 and 1062) |
| [1036](1036-the-local-gate-runs-the-server-suites-in-docker-as-ci-does.md) | The local gate runs the server suites in Docker, as CI does | Proposed |
| [1037](1037-a-resp-subscription-resyncs-on-a-restored-connection-only-in-doubt-and-otherwise-checks-its-channel.md) | A RESP subscription resyncs on a restored connection only in doubt, and otherwise checks its channel (amends 1025, 1029) | Proposed |
| [1038](1038-the-consul-provider-may-ship-in-a-prerelease-and-the-first-stable-release-never-waits-for-it.md) | The Consul provider may ship in a prerelease, and the first stable release never waits for it (amends 1007) | Proposed (amended by 1068) |
| [1039](1039-the-consul-provider-speaks-consuls-http-api-through-requests-of-its-own-and-can-share-the-hosts-httpclient.md) | The Consul provider speaks Consul's HTTP API through requests of its own, and can share the host's HttpClient | Proposed |
| [1040](1040-the-consul-provider-runs-each-operation-as-one-request-one-transaction-or-a-bounded-loop-of-a-read-and-a-check-and-set.md) | The Consul provider runs each operation as one request, one transaction or a bounded loop of a read and a check-and-set | Proposed (amended by 1064) |
| [1041](1041-consul-state-lives-in-kv-paths-of-escaped-segments-revised-by-consuls-index-and-expired-on-the-callers-clock.md) | Consul state lives in KV paths of escaped segments, revised by Consul's index and expired on the caller's clock | Proposed |
| [1042](1042-consul-sessions-delete-what-they-hold-when-they-end-and-a-grants-fencing-token-is-its-keys-creation-index.md) | Consul sessions delete what they hold when they end, and a grant's fencing token is its key's creation index (amends 1013) | Proposed |
| [1043](1043-consul-notifications-keep-a-topics-recent-messages-in-its-key-and-watches-diff-blocking-reads.md) | Consul notifications keep a topic's recent messages in its key, and watches diff blocking reads | Proposed (amended by 1059) |
| [1044](1044-a-providers-benchmark-is-a-load-harness-of-its-own-run-on-demand-against-servers-in-docker.md) | A provider's benchmark is a load harness of its own, run on demand against servers in Docker | Proposed (amended by 1053) |
| [1045](1045-a-resp-record-watch-keeps-a-record-it-reads-ahead-and-delivers-it-at-its-own-revision.md) | A RESP record watch keeps a record it reads ahead and delivers it at its own revision (amends 1029) | Proposed |
| [1046](1046-the-etcd-provider-may-ship-in-a-prerelease-and-the-first-stable-release-never-waits-for-it.md) | The etcd provider may ship in a prerelease, and the first stable release never waits for it (amends 1007) | Proposed (amended by 1068) |
| [1047](1047-the-etcd-provider-speaks-etcds-json-gateway-through-requests-of-its-own-and-can-share-the-hosts-httpclient.md) | The etcd provider speaks etcd's JSON gateway through requests of its own, and can share the host's HttpClient | Proposed |
| [1048](1048-the-etcd-provider-runs-each-operation-as-one-request-or-a-bounded-loop-of-a-read-and-a-conditional-transaction.md) | The etcd provider runs each operation as one request, or a bounded loop of a read and a conditional transaction (amends 1012) | Proposed (amended by 1060 and 1063) |
| [1049](1049-etcd-state-lives-in-keys-of-escaped-segments-revised-by-the-store-revision-and-expired-by-shared-leases.md) | etcd state lives in keys of escaped segments, revised by the store's revision and expired by shared leases | Proposed |
| [1050](1050-etcd-sessions-are-leases-that-end-what-they-bind-and-a-grants-fencing-token-is-its-keys-creation-revision.md) | etcd sessions are leases that end what they bind, and a grant's fencing token is its key's creation revision | Proposed |
| [1051](1051-etcd-notifications-are-numbered-by-their-topic-keys-version-and-watches-resume-from-the-last-revision-delivered.md) | etcd notifications are numbered by their topic key's version, and watches resume from the last revision delivered | Proposed (amended by 1056 and 1069) |
| [1052](1052-a-resp-record-watch-reads-the-records-of-the-events-queued-for-it-in-one-call.md) | A RESP record watch reads the records of the events queued for it in one call (amends 1029) | Proposed |
| [1053](1053-provider-benchmarks-share-one-harness-and-each-providers-benchmark-describes-only-its-servers.md) | Provider benchmarks share one harness, and each provider's benchmark describes only its servers (amends 1044) | Proposed |
| [1054](1054-a-provider-refuses-a-connection-without-tls-unless-its-endpoints-are-local-or-the-host-allows-it.md) | A provider refuses a connection without TLS unless its endpoints are local or the host allows it | Accepted |
| [1055](1055-the-etcd-providers-runs-pause-and-restart-the-leader-of-clusters-of-their-own-and-its-profiles-declarations-stand.md) | The etcd provider's runs pause and restart the leader of clusters of their own, and its profiles' declarations stand | Proposed |
| [1056](1056-the-watches-of-one-etcd-key-or-prefix-share-one-stream-while-it-hasnt-passed-their-revision.md) | The watches of one etcd key or prefix share one stream while it hasn't passed their revision (amends 1051) | Proposed |
| [1057](1057-a-providers-credentials-stay-strings-and-only-the-bodies-that-carry-them-are-pinned-and-zeroed.md) | A provider's credentials stay strings, and only the bodies that carry them are pinned and zeroed | Accepted |
| [1058](1058-the-consul-providers-runs-drop-their-own-connections-and-fail-over-and-restart-clusters-of-their-own-and-its-profiles-declarations-stand.md) | The Consul provider's runs drop their own connections and fail over and restart clusters of their own, and its profiles' declarations stand | Proposed |
| [1059](1059-the-watches-of-one-consul-key-or-prefix-share-one-loop-of-blocking-reads.md) | The watches of one Consul key or prefix share one loop of blocking reads (amends 1043) | Proposed |
| [1060](1060-the-calls-of-one-etcd-provider-that-add-to-a-counter-or-a-sequence-share-a-transaction-and-providers-that-contend-take-turns.md) | The calls of one etcd provider that add to a counter or a sequence share a transaction, and providers that contend take turns (amends 1048) | Proposed (amended by 1063) |
| [1061](1061-the-etcd-provider-logs-a-cleanup-that-fails-with-ids-from-its-band.md) | The etcd provider logs a cleanup that fails, with ids from its band (amends 1035) | Proposed |
| [1062](1062-the-recipes-log-a-lease-or-leadership-they-could-not-give-back-or-watch-with-ids-from-the-core-band.md) | The recipes log a lease or leadership they could not give back or watch, with ids from the core band (amends 1035) | Proposed |
| [1063](1063-an-etcd-sets-add-compares-only-the-creation-of-the-sets-members.md) | An etcd set's add compares only the creation of the set's members (amends 1048 and 1060) | Proposed |
| [1064](1064-the-consul-providers-counters-sequences-and-topics-share-a-transaction-per-provider-and-providers-that-contend-take-turns.md) | The Consul provider's counters, sequences and topics share a transaction per provider, and providers that contend take turns (amends 1040) | Accepted |
| [1065](1065-ncode-identity-takes-ncode-coordinations-releases-from-nuget-org-while-both-change-together.md) | NCode.Identity takes NCode.Coordination's releases from nuget.org while both change together (amends 1007) | Proposed |
| [1066](1066-a-package-depends-on-the-microsoft-extensions-band-of-its-target-frameworks-major-and-the-build-enforces-it.md) | A package depends on the Microsoft.Extensions band of its target framework's major, and the build enforces it | Proposed |
| [1067](1067-the-documentation-site-is-served-at-coordination-ncode-io.md) | The documentation site is served at coordination.ncode.io | Proposed |
| [1068](1068-the-etcd-and-consul-providers-ship-in-the-first-stable-release-as-stable-packages.md) | The etcd and Consul providers ship in the first stable release as stable packages (amends 1038 and 1046) | Proposed |
| [1069](1069-the-public-api-follows-one-set-of-rules-before-the-first-stable-release-freezes-it.md) | The public API follows one set of rules before the first stable release freezes it (amends 1051) | Proposed |
| [1070](1070-the-resp-suites-run-against-an-existing-server-that-a-variable-names-and-skip-the-runs-that-drop-connections.md) | The RESP suites run against an existing server that a variable names, and skip the runs that drop connections | Proposed |
| [1071](1071-every-resp-script-declares-a-key.md) | Every RESP script declares a key | Proposed |
