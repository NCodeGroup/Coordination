<!-- template:package-header -->
# NCode.Coordination.Etcd

[![CI](https://github.com/NCodeGroup/Coordination/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/NCodeGroup/Coordination/actions/workflows/ci.yml?query=branch%3Amain) [![Target framework](https://img.shields.io/badge/dynamic/xml?url=https%3A%2F%2Fraw.githubusercontent.com%2FNCodeGroup%2FCoordination%2Fmain%2Fsrc%2FNCode.Coordination.Etcd%2FNCode.Coordination.Etcd.csproj&query=%2F%2FTargetFramework%20%7C%20%2F%2FTargetFrameworks&label=target&logo=dotnet&color=512BD4)](https://www.nuget.org/packages/NCode.Coordination.Etcd#supportedframeworks-body-tab) [![License](https://img.shields.io/github/license/NCodeGroup/Coordination)](https://github.com/NCodeGroup/Coordination/blob/main/LICENSE.txt)
<!-- /template:package-header -->

The etcd provider of [NCode.Coordination](https://github.com/NCodeGroup/Coordination): coordination over etcd 3.5 or
later, through requests of its own to etcd's JSON gateway. A failover doesn't lose what etcd acknowledged, and every
primitive is supported, transactions included.

```sh
dotnet add package NCode.Coordination.Etcd
```

It adds to `NCode.Coordination`, which composes the providers and has the primitives' recipes. The primitives' interfaces
are the same on every provider, so a host can change providers without changing the code that uses them.

**Choose it when**

- A failover must never lose a lease, a leader election or a record the server acknowledged.
- You need every primitive, and your platform already runs etcd.

**Choose another when**

- No etcd runs and the team doesn't want one: choose PostgreSQL, or Consul if it already runs.
- Latency matters most, and losing state at a failover is acceptable: choose RESP.

The [documentation site](https://coordination.ncode.io/providers/etcd/) has the guide to this provider, and its
[provider comparison](https://coordination.ncode.io/providers/choose-a-provider/) helps to pick one. The rest of this readme is the reference.

## Adding it

```csharp
services.AddCoordination(coordination => coordination
    .AddEtcdProvider(etcd =>
    {
        etcd.Endpoints.Add(new Uri("https://etcd-0.internal:2379"));
        etcd.Endpoints.Add(new Uri("https://etcd-1.internal:2379"));
        etcd.UserName = "coordinator";
        etcd.Password = "...";
    })
    .Bind(new ProviderBinding(EtcdCoordinationBuilderExtensions.ProviderName)));
```

Requests go to one of `Endpoints` until it fails as unavailable, then to the next. The provider needs no client library:
it builds and disposes an `HttpClient` that allows only TLS 1.2 and 1.3 and follows no redirect, or uses the host's from
the `HttpClient` factory and never disposes it; that client's `Timeout` must be infinite. An endpoint uses `https`
unless it is `localhost`, an address in 127.0.0.0/8 or `::1`, or the host's start fails as `unsupported`;
`AllowUnencryptedConnections` allows plain http. See
[ADR-1054](https://github.com/NCodeGroup/Coordination/blob/main/docs/decisions/1054-a-provider-refuses-a-connection-without-tls-unless-its-endpoints-are-local-or-the-host-allows-it.md).

With `UserName` and `Password`, the provider authenticates and sends etcd's token, and never puts the password or the
token in a URL, a log or a message. `RequestTimeout`, 10 seconds by default, bounds each request. A request whose keys
and values exceed `MaxRequestBytes`, 1,572,864 by default as etcd's `--max-request-bytes` is, fails as
`limit-exceeded` without being sent; raise both together. An answer longer than `MaxResponseBytes`, 16,777,216 bytes
by default, fails as `limit-exceeded`, its outcome unknown for a write.

The password, which the options hold as a string, and etcd's token, which each request sends as a header's value, stay
strings in the provider's memory for its lifetime, since .NET can't zero a string; the request body that carries the
password and the answer that carries the token are zeroed once used.

## Profiles

`Profile` is `EtcdProfiles.Cluster` by default. The provider's declaration names the profile, whose consistency each
primitive but notifications declares.

- **Cluster** (`etcd-cluster`): `consistency.linearizable-across-failover`, for three or more voting members.
- **SingleMember** (`etcd-single-member`): `consistency.linearizable-until-failover`, for one member.

When the host starts, the provider fails the start on a release below 3.5, a member with errors or no leader, fewer
voting members than the profile needs, refused credentials, or a server where it can't write under its prefix or
grant a lease.

## The role

The user needs a role with `READWRITE` on the keys under `KeyPrefix`, `ncode-coordination/` by default:

```shell
etcdctl role add coordinator
etcdctl role grant-permission coordinator readwrite ncode-coordination/ --prefix=true
etcdctl user grant-role coordinator coordinator
```

## Keyspaces

A key is the prefix, the keyspace's cluster and segments, a tag such as `_r` for records, the key's segments and, for a
partition depth above 0, `p` and the depth, each ending in `/`, so the keys under a prefix form one range. A text
segment is `t` and its UTF-8 bytes, letters, digits, `-`, `.` and `_` as themselves and other bytes as `~` and two hex
digits, or past 64 characters `h` and a digest; a number is `n` and its decimal; a UUID is `u` and its 32 hex digits.
A set's members, a semaphore's slots, a group's members and a claim's windows are keys of their own under the
primitive's key and `_`. A session's marker is the tag `_a` and its lease's ID as 16 lowercase hex digits.

## Primitives

The provider serves every primitive. Record watches declare the profile's consistency and
`delivery.at-most-once-with-gap-detection`, and notifications that delivery alone; every other primitive declares the
profile's consistency and `durability.durable`, each but sequences `expiry.server-clock`, and counters and transactions
`atomicity.across-partitions`.

- **Records**: create if absent, read, compare-and-swap and compare-and-delete on the revision, take, and listing
  under a prefix in pages, each one request. A record's revision is its key's modification revision, from etcd's
  store-wide revision. A page holds the prefix's own record first, then the records below it in etcd's key order. A
  page asks etcd for no more records than `MaxResponseBytes` holds at the largest size a record takes, 107,076 bytes
  with its key, 156 at the default, so a page may hold fewer records than its limit and still carry a continuation
  token.
- **Record watches**: a watch of the record's key, or of the keys under the prefix that a listing reads, from the
  revision after the one the subscriber names, which replays every change etcd's history still holds; without a
  revision, or once etcd compacted the one to resume from, the watch resyncs at a read's revision. A deletion arrives
  at its revision, an expiry or a session's end included.
- **Transactions**: 0 to 64 conditions and two branches of up to 64 writes, as one etcd transaction, so a
  transaction also declares `atomicity.across-partitions`.
- **Occurrences**: one transaction that creates the key only when it is absent.
- **Counters**: an increment reads the counter, then writes the sum in a transaction that holds only while no other
  writer changed it; its time to live applies when it creates the counter. A batch of up to 16 reads its counters in
  one transaction and writes them in another. The increments and batches of one provider instance that wait for a
  counter go together in its next transaction, each with a count, a limit and an outcome of its own.
- **Sequences**: next and reserve read, then write the last number handed out the same way; a sequence never expires.
- **Sets**: each member is a key with its own time to live; an add counts the members first, so a set holds at most
  10,000 live members, and writes in a transaction that holds while no member was created since the count, so the adds
  of members that are present never hold up a new one.
- **Sessions**: a session is an etcd lease of whole seconds, at least 2, that holds a marker key in its keyspace. A
  keep-alive renews the lease and close revokes it, and when the lease ends etcd deletes every key bound to the
  session. A record, a member or a grant bound to a session is written only while its marker is present.
- **Membership**: each member is a key under the group's key, for its node id, attached to its session's lease; a
  session that joins again replaces its entry, and a view is one range of the group. A watch yields the view first,
  then a view at each change of the group's members.
- **Leases, semaphores and elections**: a grant creates its key, or a semaphore slot's key, whose creation revision is
  the grant's fencing token, with an owner token that renewing and releasing it need. A grant bound to a session lives
  as its session does; one with a time to live takes a lease of that time.
- **Claims**: one transaction that creates the window's key only when it is absent, with a lease of the claim's time
  to live.
- **Notifications**: a topic is a key that holds the last message's payload, of at most 4,096 bytes, and the key's
  version numbers the messages; a publish is one put. A subscription starts with a resync, then delivers each message
  in order, and resyncs before a message that skips a number and once etcd compacted the revision it would resume
  from.

An operation that reads, then writes, tries again when another writer changed what it read, up to
`MaxConflictAttempts` times, 8 by default, each after a random delay of up to 10 ms, doubled after each try, at most
200 ms; then it fails as `unavailable`, with nothing written.

A counter or a sequence that several provider instances write takes turns: a transaction that lost three tries puts a
key under the counter's, attached to a lease of 2 seconds, and writes once no earlier such key is left, while the other
instances' transactions wait. So a hot counter neither fails its callers nor starves a node, and an instance that dies
holds the others up for the rest of its lease. `MaxConflictAttempts` of 3 or less turns this off.
[ADR-1060](https://github.com/NCodeGroup/Coordination/blob/main/docs/decisions/1060-the-calls-of-one-etcd-provider-that-add-to-a-counter-or-a-sequence-share-a-transaction-and-providers-that-contend-take-turns.md)
says why.

An increment canceled while it waits adds nothing. One canceled while its transaction runs ends its own wait only, since
the transaction carries other callers' increments too, so it may have been added.

A wait for a session's end or a release reads the key or the slots it waits on, and while they hold, watches them from
that read's revision until etcd deletes one, so the wait ends at the deletion; each wait is a stream of etcd's watch of
its own. The subscriptions and the record, membership and election watches of one key or prefix share one stream of
etcd's watch while it hasn't passed their revision; a watch from an earlier revision, or one that leaves 256 of the
stream's responses unread, reads a stream of its own from the revision after the last change it read. Each stream opens
again on the next endpoint from the revision after the last change it delivered when it breaks, and so misses nothing
etcd's history still holds; every `CheckInterval`, 30 seconds by default, it reads from its member whether the
stream missed a change, and moves the stream to the next endpoint when that read fails or the stream missed one. A
response longer than `MaxResponseBytes`, which a long replay may give, makes each watch of the stream read its keys
again and resync. A time to live is an etcd lease of whole seconds, at least 2, which etcd ends; writes whose times to
live end close together share one, so a record may outlive its time to live by an eighth of it, at most a minute. A
transaction's values count toward `MaxRequestBytes`: raise it and etcd's `--max-request-bytes` together for
transactions of many large values. Turn on etcd's auto-compaction: an uncompacted history fills etcd's space quota, and
a watch further behind than the history etcd keeps resyncs.

Each stream asks etcd for each change's previous value, from which a prefix watch reads a deletion's key, and etcd
serves it at a cost to the writes the stream delivers, which is higher on etcd 3.5 than on etcd 3.7. In the [benchmark's
run](https://github.com/NCodeGroup/Coordination/blob/main/docs/benchmarks/etcd.md) of 2026-12-22, on the one machine its
page describes, 32 writers of a single member, each in a keyspace of its own with a watch, write 8,349 changes a second
on etcd 3.5, 41% of the 20,386 they write with no watch, and 13,266 on etcd 3.7, 67% of 19,823. The cost lies in etcd's
watch, not in the provider's requests or etcd's JSON gateway: one stream that a plain client holds with previous values
leaves 55% of the writes on etcd 3.5, on the gateway and on etcd's gRPC API alike, and 75% and 74% on etcd 3.7, and a
stream without them leaves 90% on etcd 3.5 and 92% on etcd 3.7. The cost follows the changes the streams deliver, not
the number of streams open: four streams of every change leave 35% on etcd 3.5 and 56% on etcd 3.7, 32 streams of keys
that no one writes slow none, and the watches that share a stream have etcd send each change once. On etcd 3.5 in these
runs, the writes that watches read ran at 35% to 55% of the rate of the writes that none reads, on a member whose data
is in memory; the benchmark didn't run one whose data is on disk, and doesn't show why etcd 3.5 serves previous values
at a higher cost.

## Logging

The provider logs, at `Warning`, each failure that it goes on from, with an event id from its band of 5000 to 5999, as
[ADR-1035](https://github.com/NCodeGroup/Coordination/blob/main/docs/decisions/1035-the-providers-log-every-failure-their-background-work-catches-with-event-ids-of-their-own.md)
and
[ADR-1061](https://github.com/NCodeGroup/Coordination/blob/main/docs/decisions/1061-the-etcd-provider-logs-a-cleanup-that-fails-with-ids-from-its-band.md)
say: 5001 when a watch's stream fails or can't be opened, 5002 when a watch's check can't read etcd, 5003 when a
stream falls behind its check, 5004 when a stream carries a response longer than `MaxResponseBytes`, 5005 when a
stream carries a change without its key, which makes the watch read its keys again and resync, 5006 when the lease of a
session that failed to open can't be revoked, so it lasts until its time to live passes, and 5007 when a turn to write
a counter or a sequence can't be given up, so the writers that wait for it go on when its lease ends. Each entry but
5003 and 5005 carries the failure as its exception, whose message can name the endpoint that failed; no entry names a
key or a topic, since they can name a tenant.
