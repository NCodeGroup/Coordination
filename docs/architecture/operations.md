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
