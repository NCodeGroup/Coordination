# 1062. The recipes log a lease or leadership they could not give back or watch, with ids from the core band

- **Status:** Proposed
- **Date:** 2026-12-24
- **Deciders:** NCode Group
- **Amends:** 1035

## Context

The recipes in `NCode.Coordination` give back what they hold once their work ends: a read-write lock and single-flight
release their lease through `ReleaseQuietlyAsync`, and a singleton gives up its leadership through
`ResignQuietlyAsync`. Each treats a provider's `CoordinationException` as the lease or leadership ending with its time
to live or its session, and goes on, so the caller's own result stands. A singleton also watches its leadership while
its work runs; a watch that fails cancels the work and the singleton campaigns again. None of the three failures reaches
anyone ([#191](https://github.com/NCodeGroup/Coordination/issues/191)).

The forces:

- **F1. What lingers has a cause.** A lease that wasn't given back holds other callers off until its time to live or its
  session ends, and a leadership that wasn't given up holds its role until its session ends. An operator who sees a
  lock or a role held by no one's work has to be able to find why.
- **F2. The caller's result stays the caller's.** The recipe returns or throws what it does without the entry.
- **F3. Hosts without logging still work.** A host that never calls `AddLogging` resolves the recipes as before.

[ADR-1021](1021-a-host-holds-one-session-for-its-lifetime-joins-its-membership-with-it-and-closes-it-as-it-stops.md)
rule 12 and
[ADR-1035](1035-the-providers-log-every-failure-their-background-work-catches-with-event-ids-of-their-own.md) rule 2
leave the band 1000 to 1999 to `NCode.Coordination`, which logs nothing yet and has no `Logging/EventIds.cs`. ADR-1035
covers the providers' background work, not a recipe's cleanup in the caller's own call, so its rules apply here only
once a record says so, as
[ADR-1061](1061-the-etcd-provider-logs-a-cleanup-that-fails-with-ids-from-its-band.md) says it for the etcd provider's
cleanups.

## Decision

**The recipes log every failure to give back a lease or a leadership, and every failed watch of a singleton's
leadership, once, as a warning with an id from `NCode.Coordination`'s band. What the recipe returns or throws is
unchanged.**

1. **What is logged.** A `CoordinationException` that `ReleaseQuietlyAsync` or `ResignQuietlyAsync` catches, and one
   that a singleton's watch of its leadership catches. A failure that the caller gets is not logged besides.
2. **Ids and levels.** `NCode.Coordination` names its ids as constants `Base + n` in its `Logging/EventIds.cs`, `Base`
   1000, and only appends (ADR-1035 rule 2). Each is `Warning`, as ADR-1035 rule 3 gives a failure that the next round
   repeats and ADR-1061 gives a cleanup that leaves something behind:

   | Id | Name | Level | A failure of |
   | --- | --- | --- | --- |
   | 1001 | `LeaseReleaseFailed` | Warning | A recipe's release of a lease it held |
   | 1002 | `LeadershipResignFailed` | Warning | A singleton's resignation of a leadership it held |
   | 1003 | `LeadershipWatchFailed` | Warning | A singleton's watch of its leadership while its work runs |

3. **Messages.** Each is a source-generated `[LoggerMessage]` extension method in the internal static partial
   `Logging/Log.cs`, says what is left and when it ends, and names no keyspace, key, role or segment. The caught
   exception is the entry's exception (ADR-1035 rule 4).
4. **Where loggers come from.** Each recipe service that logs takes an `ILogger<T>` of its own type, as ADR-1035 rule 5
   gives a component that logs for itself, and keeps a public constructor without one that logs through
   `NullLogger<T>.Instance`. Microsoft's dependency injection picks the constructor with the most parameters it can
   satisfy, so a host that registered logging gets the logger and one that didn't gets the null logger, as ADR-1035 rule
   5 falls back to `NullLoggerFactory.Instance`. The registrations of the recipes stay as they are. `NCode.Coordination`
   takes a dependency on `Microsoft.Extensions.Logging.Abstractions`, which the hosting package already has.

## Options considered

| Concern | A warning with an id | Nothing | A failure the caller gets |
| --- | --- | --- | --- |
| F1 what lingers has a cause | Yes, in the host's logs | No | Only where the caller logs it |
| F2 the caller's result | Unchanged | Unchanged | A work that succeeded throws |
| F3 hosts without logging | Unchanged, through the null logger | Unchanged | Unchanged |
| Public behavior | An entry and a dependency | None | The exceptions of every recipe |

- **A warning with an id.** Chosen: it costs nothing when nothing fails, and ADR-1035 already decided where it goes and
  what it may hold.
- **Nothing.** Rejected: the leftover ends by itself, which bounds the harm and not the search for its cause.
- **A failure the caller gets.** Rejected: the work succeeded, and the caller can do nothing about a lease or a
  leadership that ends by itself.
- **An `ILoggerFactory` from the builder.** Rejected: the recipes are registered as types that dependency injection
  builds, and a factory parameter would need a registration of its own; an `ILogger<T>` with a second constructor keeps
  them as they are.

## Consequences

- An outage of the provider logs one entry for each lease a recipe couldn't give back and each leadership a singleton
  couldn't give up or watch, beside what the callers see.
- A later entry of `NCode.Coordination` takes the next id in its band and this record's rules.
- Tests construct each recipe with a `FakeLogger<T>` where the entry matters, and with the short constructor where it
  doesn't.
- You chose wrong if operators filter these ids out because an outage logs them in bursts that say nothing more than
  the providers' own entries.

## References

- [ADR-1021](1021-a-host-holds-one-session-for-its-lifetime-joins-its-membership-with-it-and-closes-it-as-it-stops.md)
  rule 12, the bands and the message rules
- [ADR-1035](1035-the-providers-log-every-failure-their-background-work-catches-with-event-ids-of-their-own.md) rules 2
  to 5, the ids, levels, messages and loggers
- [ADR-1061](1061-the-etcd-provider-logs-a-cleanup-that-fails-with-ids-from-its-band.md), the etcd provider's cleanups
- Issue [#191](https://github.com/NCodeGroup/Coordination/issues/191)
