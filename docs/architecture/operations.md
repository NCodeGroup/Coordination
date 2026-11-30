# Operations, Outcomes and Failures

The shape of an operation, the named operations, and the outcomes, failures, options and limits that come with them. It
is one of the concept pages of the [architecture](../architecture.md).

## The Shape of an Operation

Every method of a primitive's interface has the same shape. It returns a `ValueTask`, or an `IAsyncEnumerable` for a
stream. It takes the `CoordinationKey` of the state it works on, or a value that carries its keyspace, such as a
`SessionId`, a grant or a transaction, so that the composition routes the call by keyspace. Then it takes
`OperationOptions? options`, and last a `CancellationToken`.

Acquisition never blocks. `TryAcquireAsync`, `TryLeadAsync` and `TryClaimAsync` return an outcome at once, and a caller
that needs to wait does so with a wait or a watch. The waits, `WaitForReleaseAsync` and `WaitForEndAsync`, and the
streams, such as `WatchAsync` and `SubscribeAsync`, end only by cancellation or failure.

## Named Operations

Every operation has a name of the form `<primitive>.<operation>`, such as `record.compare-and-swap`. The vocabulary is
open: `Operation` wraps a validated name, `Operations` holds the well-known operations of the built-in primitives,
and a provider or a deployment may define operations of its own. `Operations.Definitions` lists each built-in operation
with its primitive and the guarantee dimensions it carries, in this order:

| Operation | Primitive | Guarantee dimensions | Method |
| --- | --- | --- | --- |
| `session.open` | `session` | `consistency`, `durability`, `expiry` | `ISessionService.OpenAsync` |
| `session.keep-alive` | `session` | `consistency`, `expiry` | `ISessionService.KeepAliveAsync` |
| `session.close` | `session` | `consistency` | `ISessionService.CloseAsync` |
| `session.wait-for-end` | `session` | `consistency`, `expiry` | `ISessionService.WaitForEndAsync` |
| `membership.join` | `membership` | `consistency`, `durability`, `expiry` | `IMembershipService.JoinAsync` |
| `membership.leave` | `membership` | `consistency` | `IMembershipService.LeaveAsync` |
| `membership.read` | `membership` | `consistency` | `IMembershipService.ReadAsync` |
| `membership.watch` | `membership` | `consistency` | `IMembershipService.WatchAsync` |
| `lease.try-acquire` | `lease` | `consistency`, `durability`, `expiry` | `ILeaseService.TryAcquireAsync` |
| `lease.renew` | `lease` | `consistency`, `expiry` | `ILeaseService.RenewAsync` |
| `lease.release` | `lease` | `consistency` | `ILeaseService.ReleaseAsync` |
| `lease.wait-for-release` | `lease` | `consistency` | `ILeaseService.WaitForReleaseAsync` |
| `semaphore.try-acquire` | `semaphore` | `consistency`, `durability`, `expiry` | `ISemaphoreService.TryAcquireAsync` |
| `semaphore.renew` | `semaphore` | `consistency`, `expiry` | `ISemaphoreService.RenewAsync` |
| `semaphore.release` | `semaphore` | `consistency` | `ISemaphoreService.ReleaseAsync` |
| `semaphore.wait-for-release` | `semaphore` | `consistency` | `ISemaphoreService.WaitForReleaseAsync` |
| `election.try-lead` | `election` | `consistency`, `durability`, `expiry` | `IElectionService.TryLeadAsync` |
| `election.renew` | `election` | `consistency`, `expiry` | `IElectionService.RenewAsync` |
| `election.resign` | `election` | `consistency` | `IElectionService.ResignAsync` |
| `election.read` | `election` | `consistency` | `IElectionService.ReadAsync` |
| `election.watch` | `election` | `consistency` | `IElectionService.WatchAsync` |
| `claim.try-claim` | `claim` | `consistency`, `durability`, `expiry` | `IClaimService.TryClaimAsync` |
| `record.create` | `record` | `consistency`, `durability`, `expiry` | `IRecordService.CreateAsync` |
| `record.read` | `record` | `consistency` | `IRecordService.ReadAsync` |
| `record.compare-and-swap` | `record` | `consistency`, `durability`, `expiry` | `IRecordService.CompareAndSwapAsync` |
| `record.compare-and-delete` | `record` | `consistency`, `durability` | `IRecordService.CompareAndDeleteAsync` |
| `record.take` | `record` | `consistency`, `durability` | `IRecordService.TakeAsync` |
| `record.list` | `record` | `consistency` | `IRecordService.ListAsync` |
| `record-watch.watch-key` | `record-watch` | `consistency`, `delivery` | `IRecordWatchService.WatchKeyAsync` |
| `record-watch.watch-prefix` | `record-watch` | `consistency`, `delivery` | `IRecordWatchService.WatchPrefixAsync` |
| `transaction.execute` | `transaction` | `consistency`, `durability`, `expiry`, `atomicity` | `ITransactionService.ExecuteAsync` |
| `occurrence.try-record` | `occurrence` | `consistency`, `durability`, `expiry` | `IOccurrenceService.TryRecordAsync` |
| `set.add` | `set` | `consistency`, `durability`, `expiry` | `ISetService.AddAsync` |
| `set.remove` | `set` | `consistency`, `durability` | `ISetService.RemoveAsync` |
| `set.list` | `set` | `consistency` | `ISetService.ListAsync` |
| `set.clear` | `set` | `consistency`, `durability` | `ISetService.ClearAsync` |
| `counter.increment` | `counter` | `consistency`, `durability`, `expiry` | `ICounterService.IncrementAsync` |
| `counter.read` | `counter` | `consistency` | `ICounterService.ReadAsync` |
| `counter.reset` | `counter` | `consistency`, `durability` | `ICounterService.ResetAsync` |
| `counter.increment-batch` | `counter` | `consistency`, `durability`, `expiry`, `atomicity` | `ICounterService.IncrementBatchAsync` |
| `sequence.next` | `sequence` | `consistency`, `durability` | `ISequenceService.NextAsync` |
| `sequence.reserve` | `sequence` | `consistency`, `durability` | `ISequenceService.ReserveAsync` |
| `notification.publish` | `notification` | `delivery` | `INotificationService.PublishAsync` |
| `notification.subscribe` | `notification` | `delivery` | `INotificationService.SubscribeAsync` |

A guarantee that a provider declares for a primitive holds for every operation of that primitive whose definition lists
the guarantee's dimension. So a provider's `durability` declaration for `record` covers `record.create`,
`record.compare-and-swap`, `record.compare-and-delete` and `record.take`, and not `record.read` or `record.list`.
`notification.publish` and `notification.subscribe` carry only `delivery`, and `transaction.execute` and
`counter.increment-batch` alone carry `atomicity`. The dimensions and the guarantees in each are on the
[guarantees](guarantees.md) page.

The composition traces and measures every operation by its name; the [metrics catalog](../metrics.md) lists what it
records.

## Outcomes

An operation returns every expected outcome in a result, and the result's status enum names each one: a lost
compare-and-swap, a lease that another node holds, a duplicate occurrence and an ended session are statuses, not
exceptions. A status enum is appended to and never reordered, so a caller that switches on a status keeps its meaning
from one version to the next. Absence on a read is `null`, never an exception. An operation that returns a plain `bool`
or a number, such as `RenewAsync` or `IncrementAsync`, has one expected outcome besides a failure, and the answer is the
value.

| Status | Returned by | Page |
| --- | --- | --- |
| `LeaseAcquireStatus` | `ILeaseService.TryAcquireAsync`, in a `LeaseAcquireResult` | [sessions-and-ownership](sessions-and-ownership.md) |
| `SemaphoreAcquireStatus` | `ISemaphoreService.TryAcquireAsync`, in a `SemaphoreAcquireResult` | [sessions-and-ownership](sessions-and-ownership.md) |
| `ElectionStatus` | `IElectionService.TryLeadAsync`, in an `ElectionResult` | [sessions-and-ownership](sessions-and-ownership.md) |
| `ClaimStatus` | `IClaimService.TryClaimAsync` | [sessions-and-ownership](sessions-and-ownership.md) |
| `MembershipJoinStatus` | `IMembershipService.JoinAsync` | [sessions-and-ownership](sessions-and-ownership.md) |
| `KeepAliveStatus` | `ISessionService.KeepAliveAsync`, in a `KeepAliveResult` | [sessions-and-ownership](sessions-and-ownership.md) |
| `RecordWriteStatus` | `IRecordService.CreateAsync` and `CompareAndSwapAsync`, in a `RecordWriteResult` | [records-and-state](records-and-state.md) |
| `RecordDeleteStatus` | `IRecordService.CompareAndDeleteAsync` | [records-and-state](records-and-state.md) |
| `TransactionStatus` | `ITransactionService.ExecuteAsync`, in a `TransactionResult` | [records-and-state](records-and-state.md) |
| `OccurrenceStatus` | `IOccurrenceService.TryRecordAsync` | [records-and-state](records-and-state.md) |
| `NotificationKind` | `INotificationService.SubscribeAsync`, as the `Kind` of each `Notification` | [notifications-and-watches](notifications-and-watches.md) |
| `RecordChangeKind` | `IRecordWatchService.WatchKeyAsync` and `WatchPrefixAsync`, as the `Kind` of each `RecordChange` | [notifications-and-watches](notifications-and-watches.md) |

## Failures

An operation that cannot be carried out throws a `CoordinationException`. Its `Code` says what failed, and a caller
branches on the code and never on the message text. Its `OutcomeUnknown` says whether the operation may have taken
effect.

`CoordinationErrorCodes` holds the known codes:

| Code | Meaning |
| --- | --- |
| `unavailable` | The provider could not be reached or did not answer in time. |
| `unsupported` | The provider does not support what the call asks. |
| `limit-exceeded` | The call exceeds a limit of the provider's server. |
| `access-denied` | The server refused the provider's credentials. |

The vocabulary is open: a provider may add codes of its own, under the same naming rule as every other vocabulary name,
so a caller treats a code it does not know as a failure of a kind it has no branch for.

`OutcomeUnknown` is true when the request may have reached the server and applied, and false only when the provider
knows that it did not. The RESP provider reports a timed-out call as possibly applied, and the PostgreSQL provider's
statement timeout fails as `unavailable` and says whether the statement may have taken effect. The history checker
of the conformance kit records an operation with an unknown outcome as indeterminate.

Four more rules complete the contract:

- Invalid arguments throw `ArgumentException` or `ArgumentNullException` before anything is sent.
- Cancellation throws `OperationCanceledException`, and the outcome of a cancelled write is unknown.
- Guards fail closed: an occurrence, a lease or a claim never reports success when the provider cannot answer.
- Waits and streams end only by cancellation or failure.

`unsupported` covers what a declaration for a whole primitive cannot express: a transaction across partitions on a
provider that keeps atomicity within a partition only, an extension that the provider does not honor, or a key that no
binding covers. A primitive that a provider does not support at all is refused when the host starts, not when a call
runs, as the [composition](composition.md) page describes. `limit-exceeded` covers a call past a limit of the server,
such as a set past 10,000 members, a RESP count past 9,007,199,254,740,991, a PostgreSQL count past `bigint`, or a time
to live above a server's maximum.

## Options and Extensions

`OperationOptions` is the second-to-last parameter of every method. An option that every provider understands is a
property of `OperationOptions`. A setting that one provider understands is an extension: `OperationOptions.Extensions`
maps a provider-prefixed name, such as `<provider>.<setting>`, to a text value in the invariant culture, with at most 32
entries and at most 1,024 characters for each value. A provider honors each extension it knows and refuses any other as
`unsupported`, never ignoring one, so a caller that sets an extension on a provider that does not know it learns of that
at the first call. No built provider defines an extension.

## Limits

`CoordinationLimits` holds what every provider accepts, as public constants:

| Constant | Value | Applies to |
| --- | --- | --- |
| `MaxTokenLength` | 128 | The longest owner token, session token or node id, in characters. |
| `MaxContinuationTokenLength` | 1,024 | The longest continuation token of a listing, in characters. |
| `MaxValueLength` | 65,536 | The longest value of a record or of a leader, in bytes. |
| `MaxPayloadLength` | 4,096 | The longest payload of a notification, in bytes. |
| `MaxAddressLength` | 256 | The longest address of a member, in characters. |
| `MaxMetadataEntries` | 64 | The most metadata entries of a member. |
| `MaxMetadataValueLength` | 512 | The longest value of a metadata entry, in characters. |
| `MaxExtensions` | 32 | The most extensions in the options of one call. |
| `MaxExtensionValueLength` | 1,024 | The longest value of an extension, in characters. |
| `MaxPageSize` | 1,000 | The most records in one page of a listing. |
| `MaxTransactionConditions` | 64 | The most conditions of a transaction. |
| `MaxTransactionWrites` | 64 | The most writes of one branch of a transaction. |
| `MaxBatchIncrements` | 16 | The most increments of one counter batch. |
| `MaxSemaphoreCapacity` | 1,024 | The greatest capacity of a semaphore. |
| `MaxSequenceBlock` | 65,536 | The most numbers one sequence reservation takes. |
| `MaxSetMembers` | 10,000 | The most members of a set. |

A provider whose server keeps less than a limit declares the primitive unsupported. The limits on keys are on the
[keys-and-keyspaces](keys-and-keyspaces.md) page, and the longest time to live is on the
[expiry-and-time](expiry-and-time.md) page.

## Related Decisions

- [ADR-1011](../decisions/1011-an-operation-returns-its-outcome-and-throws-a-coded-failure-that-says-whether-it-may-have-taken-effect.md): An operation returns its outcome, and throws a coded failure that says whether it may have taken effect
- [ADR-1012](../decisions/1012-each-primitive-is-an-interface-whose-operations-are-named-with-the-guarantee-dimensions-they-carry.md): Each primitive is an interface whose operations are named with the guarantee dimensions they carry
