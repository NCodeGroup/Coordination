# 1037. A RESP subscription resyncs on a restored connection only in doubt, and otherwise checks its channel

- **Status:** Proposed
- **Date:** 2026-11-29
- **Deciders:** NCode Group
- **Amends:** 1025, 1029

## Context

[ADR-1025](1025-resp-notifications-and-watches-are-numbered-in-the-writing-script-published-over-pubsub-and-resync-on-any-doubt.md)
rule 5 and
[ADR-1029](1029-resp-watches-read-each-written-record-from-the-table-and-membership-events-name-their-group.md) rule 2
resync a subscription on a restored connection, on ADR-1029's reading (F5) that StackExchange.Redis raises
`ConnectionFailed` once for a connection until it is restored, then `ConnectionRestored`. A resync tells a subscriber
that it may have missed something, so it rereads what it keeps, and the notification contract's suite expects the
message published right after a subscription's first item.

What the client does (read and observed 2026-11-29):

- **Its documentation** describes `ConnectionRestored` as raised when connectivity is re-established to a node that
  previously failed.
- **Observed** through StackExchange.Redis 3.4.35, against `valkey/valkey:9.2.0` and
  `ghcr.io/microsoft/garnet:2.2.13`: 32 concurrent loops each opened a fresh multiplexer, subscribed twice to one
  channel and published one notification. In a few iterations in a thousand, the multiplexer raised
  `ConnectionRestored` with `FailureType` `None`, for its subscription or interactive connection, a few milliseconds
  after `ConnectAsync` returned and with no `ConnectionFailed` before it. In each such iteration, and in no other, the
  first subscription yielded a resync where the message was due, as two CI runs of
  [#68](https://github.com/NCodeGroup/Coordination/issues/68) did.
- **Order.** A subscription attaches its handlers before it subscribes, so a failure raised after that reaches its
  queue ahead of the restore. A signal that finds the queue full is dropped (ADR-1029 rule 1), a failure's included.

## Decision

**A restored connection resyncs a subscription only when the subscription is in doubt. Otherwise it runs the
subscription's check at once.**

1. **In doubt.** A subscription that handled a failed connection, a failed read of its number or a failed read of what
   a message names since its last resync resyncs on a restored connection.
2. **Not in doubt.** Any other restored connection runs the check of ADR-1029 rule 3 at once: a number below the last
   delivered resyncs, a number above it waits the grace and resyncs unless the messages reach the subscription, and
   the same number changes nothing. A check already waiting its grace covers it.
3. This amends ADR-1025 rule 5 and the restored connection of ADR-1029 rule 2; the rest of both rules stands.

## Options considered

- **Resync on every restore.** Rejected: a connection the client finishes opening after the connect returned resyncs
  every subscription opened in between, though none missed anything.
- **Ignore a restore whose `FailureType` is `None`.** Rejected: it rests on a meaning of the event's arguments that the
  client's documentation doesn't give.
- **Ignore a restore outside doubt.** Rejected: a failure raised before the subscription attached its handlers, or
  dropped by a full queue, would leave a lost message unnoticed until the next periodic check or message.
- **Check on a restore outside doubt.** Chosen: a reconnect after a failure resyncs at once, and any other restore
  costs one read of the number, and a grace only when the channel moved.

## Consequences

- A subscription opened as the client finishes connecting delivers the messages published after its start, with no
  resync.
- A reconnect that loses messages resyncs at once when its failure reached the subscription first, and after the grace
  otherwise, since the check finds the channel ahead.
- You chose wrong if a run that drops connections
  ([ADR-1030](1030-the-resp-providers-runs-drop-its-own-connections-restart-and-fail-over-servers-of-their-own-and-repeat-every-suite-on-clusters.md))
  shows a subscription missing messages across a restore without a resync; then every restore resyncs again, and a
  record that supersedes this one accepts the needless resyncs.

## References

- [ADR-1025](1025-resp-notifications-and-watches-are-numbered-in-the-writing-script-published-over-pubsub-and-resync-on-any-doubt.md),
  [ADR-1029](1029-resp-watches-read-each-written-record-from-the-table-and-membership-events-name-their-group.md),
  [ADR-1030](1030-the-resp-providers-runs-drop-its-own-connections-restart-and-fail-over-servers-of-their-own-and-repeat-every-suite-on-clusters.md)
- [StackExchange.Redis: Events](https://seredis.dev/Events.html), read 2026-11-29: when `ConnectionRestored` is raised
- [#68](https://github.com/NCodeGroup/Coordination/issues/68): the two CI failures, and the test runs of 2026-11-29
  through StackExchange.Redis 3.4.35 against `valkey/valkey:9.2.0` and `ghcr.io/microsoft/garnet:2.2.13`
