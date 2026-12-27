# Documentation

The documents that describe NCode.Coordination: what it decided, how larger work is designed, and the contracts it
offers. Every document in `docs/` has a line here.

## What Lives Where

- [architecture.md](architecture.md) and [assurance-case.md](assurance-case.md): the components and the rules the design
  keeps, and why the design meets its security requirements.
- [architecture/](architecture.md#concepts): the fundamentals, one page each:
  [keys and keyspaces](architecture/keys-and-keyspaces.md), [primitives](architecture/primitives.md),
  [operations, outcomes and failures](architecture/operations.md),
  [guarantees and requirements](architecture/guarantees.md), [expiry and time](architecture/expiry-and-time.md),
  [sessions and ownership](architecture/sessions-and-ownership.md),
  [records and state](architecture/records-and-state.md),
  [notifications and watches](architecture/notifications-and-watches.md), [recipes](architecture/recipes.md),
  [composition](architecture/composition.md), [providers](architecture/providers.md),
  [glossary](architecture/glossary.md).
- [best-practices-badge.md](best-practices-badge.md): where the repository meets each OpenSSF Best Practices criterion,
  for registering at bestpractices.dev.
- [best-practices-criteria.md](best-practices-criteria.md): every OpenSSF Best Practices criterion of the three levels,
  with the answer to expect, its evidence and the prompt that registers the project; the template owns it.
- [decisions/](decisions/README.md): architecture decision records, one short file per decision, with the project
  template's own decisions in [decisions/project-template/](decisions/project-template/README.md).
- [designs/](designs/_template.md): design documents for work bigger than one plan, started from
  [designs/_template.md](designs/_template.md). Each keeps its status current, and its decisions become records in
  `decisions/` as its phases land.
- [provenance.md](provenance.md): the sources consulted outside a decision record, as
  [ORIGINALITY.md](../ORIGINALITY.md) requires.
- [replies.md](replies.md): the standard replies to people outside the project, for declining an issue, closing a pull
  request and answering a claim, which the maintainers post word for word.
- [metrics.md](metrics.md): the metrics and traces catalog, every meter, instrument, attribute, activity source and
  span the project defines, which dashboards and alerts are built against.
- [benchmarks/resp.md](benchmarks/resp.md): the RESP provider's throughput and latency under concurrent load on Valkey
  and Garnet, from a run of its benchmark
  ([ADR-1044](decisions/1044-a-providers-benchmark-is-a-load-harness-of-its-own-run-on-demand-against-servers-in-docker.md)).
- [benchmarks/postgresql.md](benchmarks/postgresql.md): the PostgreSQL provider's throughput and latency under
  concurrent load on PostgreSQL 19 and 15, from a run of its benchmark
  ([ADR-1044](decisions/1044-a-providers-benchmark-is-a-load-harness-of-its-own-run-on-demand-against-servers-in-docker.md)).
- [benchmarks/etcd.md](benchmarks/etcd.md): the etcd provider's throughput and latency under concurrent load on etcd
  3.7 and 3.5, from a run of its benchmark
  ([ADR-1044](decisions/1044-a-providers-benchmark-is-a-load-harness-of-its-own-run-on-demand-against-servers-in-docker.md)).
- [benchmarks/consul.md](benchmarks/consul.md): the Consul provider's throughput and latency under concurrent load on
  Consul 2.1 and 2.0, from a run of its benchmark
  ([ADR-1044](decisions/1044-a-providers-benchmark-is-a-load-harness-of-its-own-run-on-demand-against-servers-in-docker.md)).
- [api-compatibility.md](api-compatibility.md): how the public API of the published packages evolves and is checked,
  and how the package validation baseline is kept.
- [site/](site/index.mdx): the sources of the documentation site, `https://coordination.ncode.io/`, which the
  NCodeGroup/docs toolchain builds
  ([ADR-1067](decisions/1067-the-documentation-site-is-served-at-coordination-ncode-io.md)); its C# samples are
  regions of the tests in `tests/NCode.Coordination.Site.Tests`.

## Rules

- A document changes in the same pull request as the code it describes. A pull request that changes a documented
  behavior, contract or procedure and leaves its document unchanged is incomplete.
- A document claims only what is built. Planned work is named with the issue that tracks it, never described as if it
  existed.
- A document links to a decision record rather than restating its reasoning, so the reasoning has one home.
- A new document gets a line in this index, in the same change.
