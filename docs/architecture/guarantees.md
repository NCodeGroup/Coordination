# Guarantees and Requirements

The guarantee vocabulary: the dimensions, the built-in guarantees, how a provider declares them, how a caller requires
them, and what each built provider declares. It is one of the concept pages of the
[architecture](../architecture.md).

## Dimensions

A dimension groups the guarantees that answer one question about a provider. The five known dimensions are the names in
`GuaranteeDimensions`; every guarantee definition names the dimension it belongs to.

| Dimension | Question |
| --- | --- |
| `consistency` | How a read relates to the writes before it. |
| `durability` | What stored data survives. |
| `expiry` | How an expiry is measured. |
| `delivery` | How often a notification reaches its receivers. |
| `atomicity` | Which writes of one operation apply together. |

The list is not closed: a provider or a deployment may define a dimension of its own, so a dimension that is not listed
here is not an error.

## The Built-in Guarantees

`Guarantees.Definitions` holds the definition of each built-in guarantee, in the order of the table: its dimension, the
guarantees it implies and what a provider that keeps it promises.

| Guarantee | Dimension | Implies | Meaning |
| --- | --- | --- | --- |
| `consistency.linearizable-across-failover` | `consistency` | `consistency.linearizable-until-failover` | Operations are linearizable, and stay so when the server fails over: no acknowledged write is lost. |
| `consistency.linearizable-until-failover` | `consistency` | `consistency.linearizable-within-process` | Operations are linearizable while the server's primary serves them; a failover can lose acknowledged writes. |
| `consistency.linearizable-within-process` | `consistency` | — | Operations are linearizable among the callers in one process. |
| `durability.durable` | `durability` | `durability.volatile` | An acknowledged write survives a crash of the server or of a minority of its replicas. |
| `durability.replicated-asynchronously` | `durability` | `durability.volatile` | An acknowledged write is copied to replicas after it is acknowledged, so losing the server loses only writes not yet copied. |
| `durability.volatile` | `durability` | — | An acknowledged write lasts while the server runs; a restart can lose it. |
| `expiry.server-clock` | `expiry` | `expiry.caller-clock` | The server measures every duration, so callers' clocks do not change when state expires. |
| `expiry.caller-clock` | `expiry` | — | Durations are measured on the calling node's clock, or on the server's. |
| `delivery.at-most-once-with-gap-detection` | `delivery` | `delivery.at-most-once` | Each subscriber receives a notification at most once, and is told to resync whenever it may have missed one. |
| `delivery.at-most-once` | `delivery` | — | Each subscriber receives a notification at most once; one it misses can go unnoticed. |
| `atomicity.across-partitions` | `atomicity` | `atomicity.within-partition` | The writes of one operation apply together or not at all, whichever partitions their keys belong to. |
| `atomicity.within-partition` | `atomicity` | — | The writes of one operation apply together or not at all when their keys share one partition; the provider refuses an operation across partitions. |

Implication is transitive: a provider that declares `consistency.linearizable-across-failover` also keeps
`consistency.linearizable-until-failover` and `consistency.linearizable-within-process`, so it meets a requirement of
any weaker consistency. `durability.durable` and `durability.replicated-asynchronously` each imply `durability.volatile`
but not each other. The set of guarantees a primitive keeps is closed under implication when the host starts.

Linearizable means each operation appears to take effect at one instant between its call and its return.

## How a Declaration Applies

A provider's `ProviderDeclaration` lists one `PrimitiveSupport` per primitive it offers. A primitive the provider keeps
is declared with `PrimitiveSupport.Supported(primitive, guarantees)`, and one it does not keep with
`PrimitiveSupport.Unsupported(primitive, reason)`, where the reason says in plain words why. A primitive the declaration
does not list is unsupported.

A guarantee declared for a primitive holds for every operation of that primitive whose definition lists the guarantee's
dimension; the [operations](operations.md) page names the dimensions each operation carries. A provider never emulates a
primitive with weaker guarantees than it declares.

## Requirements

A feature of an application states what it needs as a requirement:
`new FeatureRequirement(feature, primitive, guarantees) { Keyspace = … }`, added to the composition with
`ICoordinationBuilder.Require`. A requirement that lists no guarantees asks for the primitive alone. A requirement
without a keyspace is checked against the default binding only; one with a keyspace is checked against the binding that
serves that keyspace.

Two helpers add requirements for a known need. `RequireRecipe` adds one requirement per need of a recipe (see
[recipes](recipes.md)). `RequireHostSession` requires `session` with `consistency.linearizable-until-failover` and
`membership` with no guarantee. The composition checks every requirement as the host starts, and the start fails
listing every unmet one (see [composition](composition.md)).

`UseSingleNode()` declares that every caller is in one process. It lets `consistency.linearizable-within-process` meet a
requirement of either stronger consistency, and relaxes nothing else.

## Defining a Guarantee

A guarantee is a `new Guarantee(name)`. A name is lowercase letters and digits with a single `.` or `-` between them,
and at most 128 characters. A guarantee is described by `new GuaranteeDefinition(guarantee, dimension, description)
{ Implies = [...] }`, which names its dimension, says what a provider that keeps it promises and lists the guarantees it
implies.

A provider supplies definitions in `ProviderDeclaration.Definitions`, and a host supplies its own with
`ICoordinationBuilder.Define`. Two definitions of one name that agree count as one. Definitions that give a name
different meanings fail the start, and so does a name that a declaration or a requirement uses but nothing defines.

## What the Providers Declare

Each built provider declares the guarantees below for the primitives it serves. A state primitive here is any primitive
except a sequence, a record watch and a notification. Each provider lists its declaration in the code named in its
bullet.

- In-process (`InProcessProvider.CreateDeclaration` in `src/NCode.Coordination/InProcess/InProcessProvider.cs`): every
  state primitive declares `consistency.linearizable-within-process`, `durability.volatile` and `expiry.server-clock`;
  a transaction and a counter also declare `atomicity.across-partitions`. A sequence declares
  `consistency.linearizable-within-process` and `durability.volatile`. A record watch declares
  `consistency.linearizable-within-process` and `delivery.at-most-once-with-gap-detection`. A notification declares
  `delivery.at-most-once-with-gap-detection`.
- RESP (`SupportedPrimitives` in `src/NCode.Coordination.Resp/RespProvider.cs`): every state primitive declares
  `consistency.linearizable-until-failover`, `durability.volatile` and `expiry.server-clock`; a transaction and a
  counter also declare `atomicity.across-partitions`. A sequence declares `consistency.linearizable-until-failover`
  and `durability.volatile`. A record watch declares `consistency.linearizable-until-failover` and
  `delivery.at-most-once-with-gap-detection`. A notification declares `delivery.at-most-once-with-gap-detection`.
- PostgreSQL (`Declare` in `src/NCode.Coordination.PostgreSql/PostgreSqlProvider.cs`): the same as RESP, with the
  durability of the profile in place of `durability.volatile`. The profile is named in
  `src/NCode.Coordination.PostgreSql/PostgreSqlProfiles.cs`: `postgresql-standalone` and `postgresql-synchronous`
  declare `durability.durable`, and `postgresql-asynchronous`, the default, declares
  `durability.replicated-asynchronously`.
- etcd (`Declare` in `src/NCode.Coordination.Etcd/EtcdProvider.cs`): records, occurrences, sets, sessions, membership,
  leases, semaphores, elections and claims declare the profile's consistency, `durability.durable` and
  `expiry.server-clock`, transactions and counters also `atomicity.across-partitions`, sequences the profile's
  consistency and `durability.durable`, record watches the profile's consistency and
  `delivery.at-most-once-with-gap-detection`, and notifications that delivery alone. Its profiles, named in
  `src/NCode.Coordination.Etcd/EtcdProfiles.cs`, are `etcd-cluster`, the default, whose consistency is
  `consistency.linearizable-across-failover`, and `etcd-single-member`, whose consistency is
  `consistency.linearizable-until-failover`.
- Consul (`Declare` in `src/NCode.Coordination.Consul/ConsulProvider.cs`): leases, semaphores, claims, records,
  occurrences and sets declare the profile's consistency and durability and `expiry.caller-clock`, counters also
  `atomicity.across-partitions`, sessions the profile's consistency and durability and `expiry.server-clock`, and
  sequences the profile's consistency and durability; transactions are declared unsupported, since Consul's
  transactions compare no values and have no else branch, and every other primitive until the story of
  [#77](https://github.com/NCodeGroup/Coordination/issues/77) that builds it lands. Its profiles, named in
  `src/NCode.Coordination.Consul/ConsulProfiles.cs`, are `consul-cluster`, the default, whose consistency is
  `consistency.linearizable-across-failover`, and `consul-single-server`, whose consistency is
  `consistency.linearizable-until-failover`; both declare `durability.durable`.

The etcd provider's primitives, under the `etcd-cluster` profile, and the Consul provider's sessions, leases,
semaphores, claims, records, occurrences, sets, counters and sequences, under the `consul-cluster` profile, declare
`consistency.linearizable-across-failover`; the Consul provider's other primitives arrive with the stories of
[#77](https://github.com/NCodeGroup/Coordination/issues/77). Each new provider adds its bullet to this list; the
[providers](providers.md) page describes how a provider is written.

## Related Decisions

- [ADR-1002](../decisions/1002-primitives-declare-guarantees-and-the-composition-refuses-a-requirement-no-provider-meets.md): Primitives declare guarantees, and the composition refuses a requirement no provider meets
- [ADR-1003](../decisions/1003-providers-are-named-for-the-protocol-they-speak-and-carry-a-profile-per-vendor.md): Providers are named for the protocol they speak and carry a profile per vendor
- [ADR-1012](../decisions/1012-each-primitive-is-an-interface-whose-operations-are-named-with-the-guarantee-dimensions-they-carry.md): Each primitive is an interface whose operations are named with the guarantee dimensions they carry
- [ADR-1016](../decisions/1016-a-host-binds-providers-by-primitive-and-keyspace-and-its-start-fails-on-every-requirement-a-binding-cannot-keep.md): A host binds providers by primitive and keyspace, and its start fails on every requirement a binding cannot keep
