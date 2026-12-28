# Expiry and Time

How NCode.Coordination measures time: durations, time to live, the expiry authority, time windows, the holder's
deadline and sliding expiry. It is one of the concept pages of the [architecture](../architecture.md).

## Durations, Never Instants

No operation sends an instant to a server. A caller gives every expiry as a duration, and a provider applies the
duration from the moment its server applies the write, so the clock of the calling node and the clock of the server
never need to agree. A duration is measured on one clock, so skew between two clocks does not change it; an instant is
read on one clock and compared on another, so skew between them moves it.

A feature whose lifetime is an instant, such as a window boundary on the calendar, converts it to a duration on its own
clock before it calls a provider. The Time to Live section shows how, and Time Windows applies it
to claims and counters.

## Time to Live

A `TimeToLive` is how long a stored state lasts, measured from when the provider's server applies the write.

- `new TimeToLive(duration)` takes a duration above zero and at most 366 days, which is `TimeToLive.MaxDuration`. A
  duration outside that range throws `ArgumentOutOfRangeException`.
- `TimeToLive.TryCreateUntil(instant, now, skewAllowance, out ttl)` turns an instant on the caller's clock into a
  duration: the time from `now` to `instant`, lengthened by the skew allowance. It returns false when the instant plus
  the allowance is not after `now`, because every node already refuses what the state would guard, so there is nothing
  to record. The allowance only lengthens a lifetime, so the state outlives the last node that could still act on it.
- A provider rounds a time to live up to the unit its server keeps, never down, so a state never ends before its
  duration has passed. The RESP provider uses whole milliseconds. A provider refuses a time to live above its server's
  maximum as `limit-exceeded`.

## The Expiry Authority

The expiry authority is the clock that measures every duration. A provider declares it as a guarantee, and a caller
requires it like any other ([guarantees](guarantees.md)):

- `expiry.server-clock`: the provider's server measures every duration. A provider declares it wherever its server can
  measure expiry.
- `expiry.caller-clock`: the provider measures every duration on the clock of the calling node, because its server has
  no expiry of its own. A feature that requires the server's clock refuses such a provider at startup.

The in-process, RESP, PostgreSQL and etcd providers declare the server's clock for every primitive that expires. The
Consul provider declares the caller's clock for records, occurrences, sets, counters, leases, semaphores, elections and
claims, because Consul's key-value store has no expiry of its own, and the server's clock for sessions and membership,
whose expiry Consul measures ([guarantees](guarantees.md#what-the-providers-declare)). The in-process provider is its
own server and measures on the host's `TimeProvider`, which a test controls.

## Time Windows

A `TimeWindow(start, length)` is a span of time aligned to the Unix epoch. Its start is a multiple of its length from
the epoch, in UTC and whole milliseconds, so every node with the same length agrees on the windows. The length is a
whole number of milliseconds above zero and at most `TimeToLive.MaxDuration`.

- `TimeWindow.Containing(instant, length)` creates the window that holds an instant on the caller's clock.
- `Start`, `Length` and `End` give the window's bounds; `End` is the start of the next window.
- `Segment` is the start in Unix milliseconds, a key segment that names the window. A claim or a counter names its
  window with it ([keys-and-keyspaces](keys-and-keyspaces.md)).
- `TryCreateTimeToLive(now, skewAllowance, out ttl)` creates the time to live that ends the window's state at `End` plus
  the allowance, as `TimeToLive.TryCreateUntil` does for any instant.

Skew changes when a node moves to the next window; it never lets two holders claim one window, because the window's name
comes from the instant alone and the state lives until the window ends.

## The Holder's Deadline

A holder of a session, lease, semaphore slot, leadership or claim treats it as lost at a local deadline, on its own
monotonic clock. A `HolderDeadline` measures it.

- `HolderDeadline.Begin(timeProvider, timeToLive, driftAllowance)` begins the deadline before the request that grants or
  renews the ownership. Only the holder knows when it sent the request, so a deadline begun before the request never
  outlasts the grant. The time to live is the one the request asks for, never longer than the one granted.
- The drift allowance is the margin by which the deadline passes before the time to live ends: from zero up to, not
  including, the time to live.
- `Lifetime` is the time to live less the drift allowance. `Remaining` is the time left, and zero once the deadline has
  passed. `HasPassed` reports whether it has.
- A grant bound to a session lives as its session does, so its holder keeps the deadline it began before the session's
  open or before the session's latest keep-alive.

A pause can outlast the deadline, so a resource that takes writes from holders relies on the fencing token, never on the
deadline ([sessions-and-ownership](sessions-and-ownership.md)). The hosting's defaults are a session time to live of
30 seconds, a keep-alive interval of 10 seconds and a drift allowance of 2 seconds.

## Sliding Expiry

Extending a lifetime is a write that carries a new duration, measured from when the server applies it, or, on the
caller's clock, from when the caller sends it:

- a record's compare-and-swap carries a lifetime that replaces the record's;
- a set's add replaces the expiry of a member that is present;
- a session's keep-alive renews the session to the time to live the provider granted.

A counter is the exception: its time to live applies only when the increment creates it, so a window's count ends with
its window.

## Related Decisions

- [ADR-1008](../decisions/1008-expiry-is-a-duration-on-the-providers-declared-clock-and-an-instant-becomes-one-at-the-caller-with-an-allowance-for-skew.md): Expiry is a duration on the provider's declared clock, and an instant becomes one at the caller with an allowance for skew
- [ADR-1015](../decisions/1015-occurrences-fail-closed-windows-align-to-the-epoch-and-notifications-number-each-topics-messages.md): Occurrences fail closed, windows align to the epoch, and notifications number each topic's messages
- [ADR-1018](../decisions/1018-a-holders-local-deadline-starts-before-its-request-and-ends-an-allowance-for-drift-before-the-time-to-live.md): A holder's local deadline starts before its request and ends an allowance for drift before the time to live
- [ADR-1041](../decisions/1041-consul-state-lives-in-kv-paths-of-escaped-segments-revised-by-consuls-index-and-expired-on-the-callers-clock.md): Consul state lives in KV paths of escaped segments, revised by Consul's index and expired on the caller's clock
