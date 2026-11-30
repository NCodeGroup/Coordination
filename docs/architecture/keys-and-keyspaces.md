# Keys and Keyspaces

How NCode.Coordination addresses its state: keyspaces, typed keys, partitions and prefixes, and how a key reaches its
provider. It is one of the concept pages of the [architecture](../architecture.md).

## Keyspaces

A keyspace is the part of the key space one application owns: a cluster name followed by zero to eight typed segments.
`new Keyspace(cluster, segments)` creates one. The cluster is 1 to 63 lowercase letters, digits and `-`, starting and
ending with a letter or digit (`Keyspace.MaxClusterLength` is 63), and `Keyspace.MaxSegments` is 8. Two keyspaces are
equal when their clusters are equal, compared ordinally, and their segments are equal in the same order. The text form
is the cluster, then a `/` and each segment, such as `prod/cell-1/42`.

A deployment names its cluster and then structured segments, such as a cell and a tenant. A key is never a string the
caller concatenates, so two keys never collide by accident, and each provider encodes keys for its own server.

## Keys

A key is the address of one piece of coordination state: a keyspace followed by 1 to 16 segments
(`CoordinationKey.MaxSegments` is 16). `new CoordinationKey(keyspace, segments)` and `keyspace.CreateKey(segments)`
create one. The text form is the keyspace, a `:` and the segments joined by `/`, such as `prod/cell-1:refresh/42`.
Two keys are equal when their keyspaces, their segments and their `PartitionDepth` are equal.

## Segments

A `KeySegment` is one typed part of a key or of a keyspace. It has one of three kinds:

| Kind     | Holds                                                                                   |
| -------- | --------------------------------------------------------------------------------------- |
| `Text`   | 1 to 256 UTF-16 code units of well-formed UTF-16 (`KeySegment.MaxTextLength` is 256)    |
| `Number` | a 64-bit signed integer                                                                 |
| `Uuid`   | a UUID                                                                                  |

`KeySegment.FromString`, `FromInt64` and `FromGuid` create a segment, and so do the implicit conversions from `string`,
`long` and `Guid`. Segments of different kinds never equal each other: the text `"1"` is not the number 1. The text
form of a segment is the text itself, the number in invariant culture, or the UUID in the hyphenated `D` format.

## Partitions

`CoordinationKey.PartitionDepth` is the number of leading segments that keys of one partition share. It is set at
creation, defaults to 0, which means the key is its own partition, and is at most the key's segment count. Two keys
share a partition when they have the same depth above 0 and equal first segments to that depth, or when they are the
same key.

A partition matters only on a provider that keeps `atomicity.within-partition`. Such a provider refuses a transaction
or a counter batch that spans partitions, answering `unsupported`. Every built provider keeps
`atomicity.across-partitions`, so the depth never changes the outcome there; see [guarantees](guarantees.md).

## Prefixes

`key.IsPrefixOf(other)` is true when the two keys' keyspaces are equal and `other` starts with `key`'s segments, segment
by segment. The partition depths do not matter. Record listing and prefix watches take a prefix, and include the
prefix's own record.

## Routing and Scale

A binding's keyspace covers itself and every keyspace of the same cluster whose segments start with its segments. A key
goes to the binding with the longest covering keyspace, and otherwise to the default binding; see
[composition](composition.md).

A keyspace is the unit of scale. Revisions are per keyspace. The RESP provider keeps a keyspace in one cluster slot, so
a cluster spreads keyspaces, not one keyspace. The PostgreSQL provider orders a keyspace's changes on its row and keeps
each keyspace's row id in memory, so keyspaces are a bounded set: one per tenant or cluster, never one per request. A
keyspace per tenant is the usual unit.

A recipe adds at most one segment below the caller's key, so a key passed to a recipe has at most 15 segments. Logs and
telemetry never record a key or a segment, since one can name a tenant.

## Related Decisions

- [ADR-1010](../decisions/1010-vocabulary-values-are-sealed-record-classes-so-no-default-instance-skips-validation.md): Vocabulary values are sealed record classes, so no default instance skips validation
- [ADR-1014](../decisions/1014-records-carry-a-keyspace-wide-revision-and-watches-and-transactions-are-written-in-it.md): Records carry a keyspace-wide revision, and watches and transactions are written in it
- [ADR-1016](../decisions/1016-a-host-binds-providers-by-primitive-and-keyspace-and-its-start-fails-on-every-requirement-a-binding-cannot-keep.md): A host binds providers by primitive and keyspace, and its start fails on every requirement a binding cannot keep
- [ADR-1020](../decisions/1020-recipes-use-only-the-primitives-contracts-declare-the-guarantees-they-rely-on-and-wait-on-releases-and-watches.md): Recipes use only the primitives' contracts, declare the guarantees they rely on, and wait on releases and watches
- [ADR-1024](../decisions/1024-the-resp-provider-keeps-each-keyspace-in-one-cluster-slot-with-its-revision-beside-it.md): The RESP provider keeps each keyspace in one cluster slot, with its revision beside it
- [ADR-1033](../decisions/1033-postgresql-state-lives-in-tables-the-provider-migrates-shared-by-every-keyspace-with-each-keyspaces-revision-on-its-row.md): PostgreSQL state lives in tables the provider migrates, shared by every keyspace, with each keyspace's revision on its row
