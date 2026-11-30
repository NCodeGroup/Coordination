# Records and State

The primitives that hold state: records and their revisions, lifetimes, listing and transactions, and occurrences, sets,
counters and sequences. It is one of the concept pages of the [architecture](../architecture.md).

## Records

A record is a small value under a key. `IRecordService` holds its operations. A `StoredRecord` is the `Key`, the
`Value` and the `Revision` of the write that produced it. The value is opaque bytes, at most 65,536; a caller encrypts
what must stay unreadable, because the product stores the bytes as given.

- `CreateAsync` writes a record only when its key is absent, with a `RecordLifetime` (see Lifetimes below). It never
  returns `NotFound`.
- `ReadAsync` returns the `StoredRecord`, or `null` when the key is absent.
- `CompareAndSwapAsync` replaces a record only when its revision is the expected one. The lifetime it carries replaces
  the record's, so a sliding expiry is a write (see [expiry and time](expiry-and-time.md)).
- `CompareAndDeleteAsync` deletes a record only when its revision is the expected one.
- `TakeAsync` reads and deletes a record in one atomic step, so one caller takes each record. It returns `null` when the
  key is absent.
- `ListAsync` lists the records under a prefix (see Listing below).

`CreateAsync` and `CompareAndSwapAsync` return a `RecordWriteResult`: a `Status`, the `Revision` of the write or `null`
when nothing was written, and `IsWritten`. A value above the limit is an argument error, and the provider reads the
value before the returned task completes, so a caller may reuse its buffer afterwards.

| Outcome | Meaning |
| --- | --- |
| `Written` | The record was written. |
| `Conflict` | The record's state differed from what the write required. |
| `NotFound` | The record to replace does not exist. |
| `SessionEnded` | The session the record was to be bound to has ended. |

`CompareAndDeleteAsync` returns a `RecordDeleteStatus`.

| Outcome | Meaning |
| --- | --- |
| `Deleted` | The record was deleted. |
| `Conflict` | The record's revision differed from the one expected. |
| `NotFound` | The record does not exist. |

## Revisions

A `Revision` is the position of a write among the writes of a keyspace. It is a positive number, and it is greater for
every later write in the same keyspace, though not necessarily consecutive: a caller compares two revisions and never
counts the distance between them. Revisions compare with `<`, `>`, `<=`, `>=` and `CompareTo`, and `null` is earlier
than any revision. A revision is only meaningful within its keyspace (see [keys and keyspaces](keys-and-keyspaces.md)).

A record carries the revision of the write that produced it, and that revision is what a conditional write checks:
`CompareAndSwapAsync` and `CompareAndDeleteAsync` act only on the revision a caller read, so a write based on a stale
read returns `Conflict` instead of overwriting a newer value. The revision of a listing page and of a transaction's
result is the revision of the keyspace at that point, which a watch resumes from (see
[notifications and watches](notifications-and-watches.md)).

## Lifetimes

A `RecordLifetime` says how long a record lasts, and every write that stores a value carries one. A new write's lifetime
replaces the lifetime of the record it overwrites.

| Lifetime | Meaning |
| --- | --- |
| `RecordLifetime.Persistent` | The record lasts until it is deleted. |
| `RecordLifetime.ForTimeToLive(ttl)` | The record ends a time to live after the write (see [expiry and time](expiry-and-time.md)). |
| `RecordLifetime.ForSession(id)` | The record lasts as long as the session (see [sessions and ownership](sessions-and-ownership.md)). |

A write that binds a record to a session that has ended is not applied and returns `SessionEnded`.

## Listing

`ListAsync(prefix, RecordPageRequest)` returns a `RecordPage` of the records whose key the prefix is a prefix of,
including the record at the prefix itself, in an order the provider chooses. A `RecordPageRequest` has a `Limit`, up to
1,000 records, and a `ContinuationToken`, up to 1,024 characters, which is `null` for the first page. A `RecordPage` has
the `Records` of the page, a `ContinuationToken` that reads the page after it, and the `Revision` of the keyspace that
the page reflects. Each page is consistent on its own.

A page can be short or empty and still carry a token, so a caller pages on until a page has none. The token is opaque:
a caller passes it back unchanged. A cache lists first, then watches from the revision of its listing.

## Transactions

`ITransactionService.ExecuteAsync(RecordTransaction)` checks conditions on several records, then applies one set of
writes when they all hold and another when one does not, in one atomic step. A `RecordTransaction` has these parts:

- 0 to 64 conditions, each on one key.
- 1 to 64 writes to apply when every condition holds.
- 0 to 64 writes to apply when a condition does not hold, none by default.
- One keyspace for every key, and each key written at most once per branch.

A `RecordCondition` is one of these kinds.

| Kind | Meaning |
| --- | --- |
| `Absent` | The record does not exist. |
| `RevisionEquals` | The record exists and has the given revision. |
| `ValueEquals` | The record exists and has the given value. |

A `RecordWrite` is one of these kinds.

| Kind | Meaning |
| --- | --- |
| `Put` | The record is written with a value and a lifetime. |
| `Delete` | The record is deleted. |

A `TransactionResult` has a `Status`, `Succeeded`, which is true only when every condition held and the writes on
success applied, and the `Revision` of the keyspace after the transaction, which is the revision it was evaluated at
when nothing was written.

| Outcome | Meaning |
| --- | --- |
| `Succeeded` | Every condition held, and the writes on success applied. |
| `Failed` | A condition did not hold, and the writes on failure applied. |
| `SessionEnded` | The writes of the branch the conditions chose bind a record to a session that has ended, so nothing was written. |

Atomicity across partitions depends on the provider. Two keys share a partition when they have the same partition depth
above 0 and equal leading segments to that depth, or are the same key (see [keys and keyspaces](keys-and-keyspaces.md)).
A provider that keeps only `atomicity.within-partition` refuses a transaction across partitions with the code
`unsupported` (see [guarantees](guarantees.md)).
