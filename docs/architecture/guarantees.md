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
