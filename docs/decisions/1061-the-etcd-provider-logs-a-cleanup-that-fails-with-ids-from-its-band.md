# 1061. The etcd provider logs a cleanup that fails, with ids from its band

- **Status:** Proposed
- **Date:** 2026-12-23
- **Deciders:** NCode Group
- **Amends:** 1035

## Context

[ADR-1035](1035-the-providers-log-every-failure-their-background-work-catches-with-event-ids-of-their-own.md) rule 1 logs
the failures that a provider's background work catches and goes on from. The etcd provider also catches a failure inside
a caller's own operation, where it cleans up: a session's open that fails after its lease is granted revokes the lease,
and a group of increments that gives up its turn deletes the turn's keys
([ADR-1060](1060-the-calls-of-one-etcd-provider-that-add-to-a-counter-or-a-sequence-share-a-transaction-and-providers-that-contend-take-turns.md)
rule 8). When the cleanup fails too, the caller gets the first failure, and the second is known to no one
([#147](https://github.com/NCodeGroup/Coordination/issues/147)).

The forces:

- **F1. What lingers has a cause.** A lease that wasn't revoked keeps a session's marker in etcd until its time to live
  passes, and a turn that wasn't deleted stops a counter's writers for up to 2 seconds. An operator who sees either has
  to be able to find why.
- **F2. The caller's failure stays the caller's.** The failure that ended the operation is the one it throws.
- **F3. No noise.** An entry that no one can act on hides the ones that someone can.

The provider's watches log through the loggers of its host already, with ids 5001 to 5005 in the band 5000 to 5999
([ADR-1047](1047-the-etcd-provider-speaks-etcds-json-gateway-through-requests-of-its-own-and-can-share-the-hosts-httpclient.md)
rule 11), so an entry needs no dependency and no public member.

## Decision

**The etcd provider logs every cleanup that fails and that it goes on from, once, as a warning with an id of its own in
its band. The operation's own failure reaches the caller unchanged.**

1. **What is logged.** The failure of a request whose only purpose is to remove what an operation left in etcd, and that
   etcd removes by itself later. A failure that the caller gets is not logged besides.
2. **Ids and levels.** Both are `Warning`, as the hosting package's `SessionCloseFailed` is for the same leftover:

   | Id | Name | Level | A failure of |
   | --- | --- | --- | --- |
   | 5006 | `SessionLeaseRevokeFailed` | Warning | The revoke of the lease of a session that failed to open |
   | 5007 | `TurnReleaseFailed` | Warning | The delete of a turn that no write used |

3. **Messages.** Each message says what is left and when it ends, and names no keyspace, key or lease. The exception is
   the cleanup's failure (ADR-1035 rule 4).

## Options considered

| Concern | A warning with an id | Nothing | Both failures in the caller's exception |
| --- | --- | --- | --- |
| F1 what lingers has a cause | Yes, in the host's logs | No | Only where the caller logs it |
| F2 the caller's failure | Unchanged | Unchanged | An aggregate that every caller has to take apart |
| F3 noise | At most one entry for an operation that failed | None | None |
| Public behavior | An entry | None | The exceptions of an open |

- **A warning with an id.** Chosen: it costs nothing when nothing fails, and ADR-1035 already decided where it goes and
  what it may hold.
- **Nothing.** Rejected: the leftover ends by itself, which bounds the harm and not the search for its cause.
- **Both failures in the caller's exception.** Rejected: the caller can do nothing about the second, and its code would
  hide the first's.
- **`Debug`, as ADR-1035 rule 3 gives a teardown that leaves nothing to do.** Rejected: these leave something in etcd
  that others can see or wait for.

## Consequences

- An outage of etcd while sessions open logs one entry for each open that failed after its lease was granted, beside
  the failure that the caller handles.
- A later cleanup in the etcd provider takes the next id and this record's rule.
- You chose wrong if operators filter these ids out because an outage logs them in bursts that say nothing more than the
  callers' own failures.

## References

- [ADR-1021](1021-a-host-holds-one-session-for-its-lifetime-joins-its-membership-with-it-and-closes-it-as-it-stops.md)
  rule 12, the message rules and the hosting's `SessionCloseFailed`
- [ADR-1035](1035-the-providers-log-every-failure-their-background-work-catches-with-event-ids-of-their-own.md) rules 1
  to 5, what the providers log, its ids, levels and messages
- [ADR-1050](1050-etcd-sessions-are-leases-that-end-what-they-bind-and-a-grants-fencing-token-is-its-keys-creation-revision.md),
  a session's lease and marker
- Issue [#147](https://github.com/NCodeGroup/Coordination/issues/147)
