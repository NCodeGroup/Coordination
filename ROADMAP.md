# Roadmap

What NCode.Coordination intends to do over the next year. Open issues hold the detail and the current state; this page
is the direction. It is reviewed at least once a year and when a release changes it.

## Scope

NCode.Coordination covers what [README.md](README.md) describes. A feature outside that starts as an issue, where the
maintainers say whether it fits.

## Next Twelve Months

- **The first stable release.** NCode.Coordination 1.0.0, the first stable release, ships every primitive and recipe, the conformance kit, and the
  in-process, RESP, PostgreSQL, etcd and Consul providers as stable packages
  ([ADR-1007](docs/decisions/1007-the-first-stable-release-carries-the-whole-model-proven-on-three-providers-and-by-its-first-consumer.md),
  [ADR-1068](docs/decisions/1068-the-etcd-and-consul-providers-ship-in-the-first-stable-release-as-stable-packages.md),
  [epic](https://github.com/NCodeGroup/Coordination/issues/226)). From then on every change is tracked and the public API
  evolves additively ([docs/api-compatibility.md](docs/api-compatibility.md)).
- **First-consumer adoption.** NCode.Identity keeps its shared state on NCode.Coordination and takes each release from
  nuget.org
  ([ADR-1065](docs/decisions/1065-ncode-identity-takes-ncode-coordinations-releases-from-nuget-org-while-both-change-together.md)).
- **More vendor profiles.** Profiles for servers beyond the ones each provider declares, added without breaking a
  contract ([ADR-1003](docs/decisions/1003-providers-are-named-for-the-protocol-they-speak-and-carry-a-profile-per-vendor.md)).
- **A native coordination server.** Considered only for a need no provider meets
  ([ADR-1000](docs/decisions/1000-ncode-coordination-is-a-general-coordination-library-for-the-nodes-of-a-cluster.md)).
- **Supply chain.** Keep external inputs pinned and current
  ([ADR-0008](docs/decisions/project-template/0008-external-inputs-are-pinned-and-kept-current.md)),
  and raise the OpenSSF Scorecard score where the repository controls it
  ([ADR-0020](docs/decisions/project-template/0020-github-projects-are-scored-by-openssf-scorecard.md)).
- **OpenSSF Best Practices.** Reach the silver level, which needs a second owner for continuity
  ([GOVERNANCE.md](GOVERNANCE.md#continuity), [docs/best-practices-badge.md](docs/best-practices-badge.md)).

## Not Planned

- **A message broker.** Durable queues, routing and consumer groups belong to a broker or a job dispatcher
  ([ADR-1005](docs/decisions/1005-notifications-carry-a-sequence-and-tell-a-subscriber-to-resync-and-the-product-brokers-no-messages.md)).
- **A database, a cache or a storage server.** Providers run over existing servers; a native coordination server is
  considered only for a need no provider meets
  ([ADR-1000](docs/decisions/1000-ncode-coordination-is-a-general-coordination-library-for-the-nodes-of-a-cluster.md)).
- **Actors and RPC between nodes.** Membership and singletons are in scope; an actor programming model is not.
