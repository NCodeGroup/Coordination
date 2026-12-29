# 1069. The public API follows one set of rules before the first stable release freezes it

- **Status:** Proposed
- **Date:** 2026-12-29
- **Deciders:** NCode Group
- **Amends:** 1051

## Context

The first stable release, 1.0.0, freezes the public API of the eight packages: from it on, the surface evolves
additively, a removal or a changed signature waits for the next major version, and package validation compares each
release with the one before it ([Public API compatibility](../api-compatibility.md)). Until then, each package lists
its whole surface in its `PublicAPI.Unshipped.txt`, 1,278 lines across NCode.Coordination.Abstractions,
NCode.Coordination, NCode.Coordination.Hosting, NCode.Coordination.Testing and the RESP, PostgreSQL, etcd and Consul
providers, and a break costs a caller of the prereleases only the change itself. A name that differs from one package
to the next for one concept, or a type that differs from its neighbors for one kind of value, is cheap to fix before
the freeze and is carried through a whole major version after it.

## Decision

**The public surface follows the rules below when the first stable release freezes it, and the 1.0.0 release moves
every `PublicAPI.Unshipped.txt` entry into `PublicAPI.Shipped.txt` with `./build/Update-PublicApi.ps1 -Release`;
from then on, the surface grows by additions that follow the same rules.**

1. **One name per concept.** A concept that several packages expose has one name in all of them. The time between
   two checks of each watch and subscription is `CheckInterval` on `RespProviderOptions`,
   `PostgreSqlProviderOptions` and `EtcdProviderOptions`; ADR-1051 rule 9 names the etcd option
   `WatchCheckInterval`, and this record names it `CheckInterval`. Where two words name two concepts, such as the
   skew between clocks (ADR-1008) and a holder's drift (ADR-1018), both stay.
2. **Immutable arrays for collections.** A member that returns a collection, and a value that holds one, use
   `ImmutableArray<T>`, as `CoordinationKey.Segments`, `CounterBatchResult.Counts` and
   `PostgreSqlSchema.GetMigrations` do. Options are the exception: a configuration binder fills their collections,
   so `EtcdProviderOptions.Endpoints`, `CoordinationHostOptions.KeyspaceSegments` and
   `CoordinationHostOptions.Metadata` are `List<T>` and `Dictionary<TKey, TValue>` properties.
3. **Sealed types.** Every public class is sealed or static, and every value is a sealed record class (ADR-1010). The
   exceptions are the conformance kit's abstract suites, `ProviderContractTests` and one for each primitive, which a
   provider's tests derive from: their helpers are protected, and their public `InitializeAsync` and `DisposeAsync`
   are the ones xUnit's `IAsyncLifetime` requires.
4. **Result flags read as questions.** A result's flag is `Is` and a participle, such as
   `LeaseAcquireResult.IsAcquired`, `RecordWriteResult.IsWritten` and `ElectionResult.IsElected`.
   `TransactionResult.Succeeded` keeps the name of the `TransactionStatus.Succeeded` it reports.
5. **Options are classes a configuration binds.** A provider's options and the host's options are classes with
   settable properties and their defaults, which a configuration section binds.
6. **Open vocabularies keep public constructors.** Profiles are an open vocabulary (ADR-1003 rule 4), so
   `RespProfile`, `PostgreSqlProfile`, `EtcdProfile` and `ConsulProfile` keep public constructors beside the
   profiles each provider declares. A value that only a provider builds, such as `CounterBatchResult`, takes its
   items as an `IEnumerable<T>`, without `params`. `HolderDeadline` stays public, since the documentation site
   teaches a holder to read it.

## Options considered

1. **Freeze the surface as it stands.** It costs nothing before the release, and every inconsistency stays for the
   whole major version: a caller learns two names for one option, and a later fix adds an alias that is frozen too.
2. **Fix with obsolete aliases.** Keeping each old name beside the new one, marked `[Obsolete]`, protects callers of
   a stable release; before 1.0.0 nothing is stable, so the aliases protect no one and become part of the frozen
   surface.
3. **`IReadOnlyList<T>` for every collection.** An interface lets a member return any list, but the values already
   hold `ImmutableArray<T>` (ADR-1010 rule 2), and moving them all costs more than moving the one member that
   differs.
4. **Walk the surface and fix it before the freeze.** The chosen option: the breaks happen while they are free, and
   the rules give a reviewer of each later addition one standard to read it against.

## Consequences

- A host configures the etcd provider's check with `CheckInterval`, in code and in its configuration section, as it
  configures the RESP and PostgreSQL providers' checks.
- A host that applies the PostgreSQL schema itself reads `GetMigrations` as an `ImmutableArray<T>`, whose count is
  `Length`.
- A review of each public addition checks it against these rules, since from 1.0.0 on a member that breaks them
  stays until the next major version.
- The 1.0.0 release runs `./build/Update-PublicApi.ps1 -Release`; until then, the surface stays in
  `PublicAPI.Unshipped.txt`.

## References

- [Public API compatibility](../api-compatibility.md): how the public API is tracked, checked and evolved
- [ADR-1003](1003-providers-are-named-for-the-protocol-they-speak-and-carry-a-profile-per-vendor.md): Providers are
  named for the protocol they speak and carry a profile per vendor
- [ADR-1007](1007-the-first-stable-release-carries-the-whole-model-proven-on-three-providers-and-by-its-first-consumer.md):
  The first stable release carries the whole model, proven on three providers and by its first consumer
- [ADR-1008](1008-expiry-is-a-duration-on-the-providers-declared-clock-and-an-instant-becomes-one-at-the-caller-with-an-allowance-for-skew.md):
  Expiry is a duration on the provider's declared clock, and an instant becomes one at the caller with an allowance
  for skew
- [ADR-1010](1010-vocabulary-values-are-sealed-record-classes-so-no-default-instance-skips-validation.md): Vocabulary
  values are sealed record classes, so no default instance skips validation
- [ADR-1018](1018-a-holders-local-deadline-starts-before-its-request-and-ends-an-allowance-for-drift-before-the-time-to-live.md):
  A holder's local deadline starts before its request and ends an allowance for drift before the time to live
- [ADR-1051](1051-etcd-notifications-are-numbered-by-their-topic-keys-version-and-watches-resume-from-the-last-revision-delivered.md):
  etcd notifications are numbered by their topic key's version, and watches resume from the last revision delivered
- [ADR-1068](1068-the-etcd-and-consul-providers-ship-in-the-first-stable-release-as-stable-packages.md): The etcd
  and Consul providers ship in the first stable release as stable packages
- [ADR-0131](project-template/0131-public-api-is-tracked-and-evolves-compatibly.md): Public API is tracked and
  evolves compatibly
- [ADR-0136](project-template/0136-packages-follow-semantic-versioning-and-the-assembly-version-moves-only-with-the-major.md):
  Packages follow semantic versioning, and the assembly version moves only with the major
- [ADR-0147](project-template/0147-packages-are-validated-against-the-last-published-package.md): Packages are
  validated against the last published package
- [ADR-0157](project-template/0157-a-pre-release-library-sets-no-package-validation-baseline.md): A pre-release
  library sets no package validation baseline
- [#227](https://github.com/NCodeGroup/Coordination/issues/227): Review the public API before the 1.0.0 freeze
