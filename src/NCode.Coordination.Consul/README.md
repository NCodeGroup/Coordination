<!-- template:package-header -->
# NCode.Coordination.Consul

[![CI](https://github.com/NCodeGroup/Coordination/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/NCodeGroup/Coordination/actions/workflows/ci.yml?query=branch%3Amain) [![Target framework](https://img.shields.io/badge/dynamic/xml?url=https%3A%2F%2Fraw.githubusercontent.com%2FNCodeGroup%2FCoordination%2Fmain%2Fsrc%2FNCode.Coordination.Consul%2FNCode.Coordination.Consul.csproj&query=%2F%2FTargetFramework%20%7C%20%2F%2FTargetFrameworks&label=target&logo=dotnet&color=512BD4)](https://www.nuget.org/packages/NCode.Coordination.Consul#supportedframeworks-body-tab) [![License](https://img.shields.io/github/license/NCodeGroup/Coordination)](https://github.com/NCodeGroup/Coordination/blob/main/LICENSE.txt)
<!-- /template:package-header -->

The Consul provider of [NCode.Coordination](https://github.com/NCodeGroup/Coordination): coordination over Consul
2.0 or later, through requests of its own to Consul's HTTP API. A failover doesn't lose what Consul acknowledged.

```sh
dotnet add package NCode.Coordination.Consul
```

It adds to `NCode.Coordination`, which composes the providers and has the primitives' recipes. The primitives' interfaces
are the same on every provider, so a host can change providers without changing the code that uses them.

**Choose it when**

- Your platform already runs Consul, such as for service discovery.
- A failover must never lose a lease, a leader election or a record the server acknowledged.

**Choose another when**

- You need transactions, which Consul can't give: choose etcd.
- You need sessions that last less than 10 seconds: choose RESP, PostgreSQL or etcd.

The [documentation site](https://coordination.ncode.io/providers/consul/) has the guide to this provider, and its
[provider comparison](https://coordination.ncode.io/providers/choose-a-provider/) helps to pick one. The rest of this readme is the reference.

## Adding it

```csharp
services.AddCoordination(coordination => coordination
    .AddConsulProvider(consul =>
    {
        consul.Address = new Uri("https://consul.internal:8501");
        consul.Token = "...";
    })
    .Bind(new ProviderBinding(ConsulCoordinationBuilderExtensions.ProviderName)));
```

The provider builds and disposes an `HttpClient` that allows only TLS 1.2 and 1.3 and follows no redirect, or uses
the host's, whose `Timeout` must be infinite or longer than its longest request, 63.125 seconds with the default
settings, and never disposes it. The address uses `https` unless it is `localhost`, an address in 127.0.0.0/8 or `::1`,
or the host's start fails as `unsupported`; `AllowUnencryptedConnections` allows plain http. The ACL `Token` goes only
in the `X-Consul-Token` header. `Datacenter` names the datacenter of each request but the agent's version request, the
agent's by default. `RequestTimeout`, 10 seconds by default, bounds each request, but a read that waits for a change
takes up to 50 seconds, a sixteenth of that and `RequestTimeout` more; an answer over `MaxResponseBytes`, 16,777,216
bytes by default, and a transaction of more than 64 operations or a body over 524,288 bytes fail as `limit-exceeded`.

## Profiles

`Profile` is `ConsulProfiles.Cluster` by default. Both declare `durability.durable`; a host on a dev-mode agent,
which keeps its state in memory, passes a `ConsulProfile` of its own that declares `durability.volatile`.

- **Cluster** (`consul-cluster`): `consistency.linearizable-across-failover`, for three or more servers.
- **SingleServer** (`consul-single-server`): `consistency.linearizable-until-failover`, for one server.

The host's start fails on a release below 2.0, no leader, fewer servers than the profile needs, or a token that
can't write under its prefix or create a session.

A failover lasts as long as the servers take to elect a new leader, and calls fail as `unavailable` meanwhile: about 7
seconds at Consul's default `raft_multiplier` of 5. HashiCorp recommends a `raft_multiplier` of 1 in production, at
which the provider's own tests saw a paused leader replaced within 3 seconds
([ADR-1058](https://github.com/NCodeGroup/Coordination/blob/main/docs/decisions/1058-the-consul-providers-runs-drop-their-own-connections-and-fail-over-and-restart-clusters-of-their-own-and-its-profiles-declarations-stand.md)).

On Consul 2.0.4, a server closes an RPC stream, the connection on which another server or a client agent sends it
requests, once the stream waits more than `rpc_handshake_timeout`, 5 seconds by default, between two requests. A request
that the agent at `Address` forwards to the leader on such a stream then fails with `rpc error making call: EOF`, which
the agent answers with 500, and the provider reports it as `unavailable`, with its outcome unknown for a write, which
may have been applied. Consul 2.1.1 keeps such streams open. On 2.0.4, `limits { rpc_handshake_timeout = "0s" }` in each
server's configuration avoids the failure, but also keeps open a connection that never completes its handshake, which
HashiCorp advises against ([hashicorp/consul#23923](https://github.com/hashicorp/consul/issues/23923)).

## The ACL policy

The token's policy names the key prefix, `ncode-coordination/` by default and the host's `KeyPrefix` otherwise:

```hcl
key_prefix "ncode-coordination/" { policy = "write" }
session_prefix "" { policy = "write" }
```

## Keyspaces

A key is a path of the prefix, the keyspace's cluster and segments, a tag such as `_r` for records, the key's
segments and, past depth 0, `p` and its partition depth, each ending in `/`. A text segment is `t` and its UTF-8
bytes, other than letters, digits, `-`, `.` and `_` as `~` and two hex digits, or `h` and a digest past 64
characters; a number is `n` and its decimal; a UUID is `u` and its hex digits.

## Primitives

The provider serves sessions, membership, leases, semaphores, elections, claims, records, record watches, occurrences,
sets, counters, sequences and notifications. It declares transactions unsupported, since Consul's transactions compare
no values and have no else branch. Each served primitive but notifications declares the profile's consistency, and
each but record watches and notifications its durability; sessions and membership declare `expiry.server-clock`,
each other but sequences, record watches and notifications `expiry.caller-clock`, counters
`atomicity.across-partitions`, and record watches and notifications `delivery.at-most-once-with-gap-detection`.

- **Sessions**: a session is a Consul session of its time to live rounded up to whole seconds and to at least 10, with
  the `delete` behavior and no health check, on the node of the agent the provider calls; above 86,400 seconds it
  fails as `limit-exceeded`. It locks a marker key in its keyspace, and everything bound to it is a key it locks, which
  Consul deletes when the session ends. A keep-alive renews it with the time to live Consul gives, which may be longer
  under load; a close destroys it; a wait reads it in blocking reads until it is gone. Consul ends a session that
  nobody renews at least its time to live and up to twice it late, and a leader's failover restarts that time, so a
  holder relies on its own deadline and on its fencing token; removing the agent's node ends its sessions early.
- **Lock delay**: off, unless the option extension `consul.lock-delay` on the opening of a session sets it, as a whole
  number of `ms` or `s` up to 60 seconds; within it, Consul refuses to lock a key that the ended session held, and an
  acquire answers held. Every other operation refuses the extension as `unsupported`.
- **Leases**: a grant is the resource's key, which holds its owner token, 128 random bits, and which its session locks
  or whose flags hold its deadline; the index at which Consul created the key is its fencing token, above every earlier
  grant's. An acquire reads the key, then creates it in one transaction, or replaces one past its deadline; the session
  that holds it gets its grant back. A renewal and a release read the key, check both tokens, then write or delete it
  while its index is unchanged. A wait reads the key in blocking reads until it is gone, and again once its deadline
  passes on the host's clock.
- **Semaphores**: a key under the resource holds the capacity, and each slot is a key of its own, granted as a lease's
  key is. An acquire reads the capacity and every slot in one consistent read, then creates the lowest free slot in a
  transaction that writes the capacity again while it is unchanged, so the acquires of one semaphore follow one another.
  Each attempt, and each read of a wait for a release, reads up to 1,025 keys at the largest capacity, 1,024, which
  `MaxResponseBytes` must hold.
- **Claims**: one transaction creates the window's key under the name only when it is absent, with the time to live's
  deadline; a key past its deadline is replaced.
- **Occurrences**: one transaction that creates the key only when it is absent; a key past its deadline is replaced.
- **Counters**: an increment reads the counter, then writes the sum in a transaction that holds only while no other
  writer changed it; its time to live applies when it creates the counter. A batch of up to 16 reads its counters at
  once and writes them in one transaction. The increments and batches of one provider instance that wait for counters
  go together in its next transaction, up to 20 counters, each call with a count, a limit and an outcome of its own.
- **Sequences**: next and reserve read, then write the last number handed out the same way, and those of one provider
  instance share its next transaction too, up to 20 sequences; a sequence never expires.
- **Sets**: each member is a key of its own with its own time to live, and the set's key holds its number of members,
  so a set holds at most 10,000 live members. An add to a set of 10,000 members reads every member, which
  `MaxResponseBytes` must hold, and makes room by deleting one past its deadline.
- **Records**: a record is a key whose modify index is its revision. A create is one transaction that writes the key
  only when it is absent, and replaces one past its deadline; a read is one consistent read; a compare-and-swap, a
  compare-and-delete and a take read the record, then write or delete it in a transaction that holds only while its
  index is unchanged. A listing's page reads every record under the prefix in one consistent read, which
  `MaxResponseBytes` must hold, orders them by the digests of their paths, and gives a continuation token of 43
  characters and a revision no lower than any record it lists. A record bound to a session is a key its session locks,
  and a write that takes the record off the session releases the session's lock.
- **Membership**: a member is a key under the group for its node id, which holds its address and metadata and which
  its session locks, so it leaves when the session ends. A join reads the group's members, then locks the member's key
  and deletes the session's entries under other node ids in one transaction that holds only while none of them changed
  and the session holds its marker; a node id whose key another session holds is taken. A leave deletes the session's
  entries the same way, and a view is one consistent read of the group's members.
- **Elections**: a leadership is granted as a lease is, on the role's key, which also holds the leader's value, up to
  65,536 bytes; the index at which Consul created the key is its term, and a renewal keeps the value.
- **Notifications**: a topic is one key that holds its last message's number and its most recent messages,
  `MessagesPerTopic`, 16 by default and 1 to 64, of up to 4,096 bytes each. A publish reads the topic, then writes it
  with the next message in a transaction that holds only while no other publisher changed it. The publishes of one
  provider instance that wait for topics go together in its next transaction, numbered in the order they came, up to
  `MessagesPerTopic` messages a topic and 64 for all its topics. A subscriber more than `MessagesPerTopic` messages
  behind resyncs.
- **Watches**: a subscription, a record watch, a membership watch and an election watch each start from one
  consistent read, then take the answers of the one loop of blocking reads that the provider's watches of their key or
  prefix share, paced to 2 in a burst and then one each 250 ms when values churn, and deliver what each answer changed.
  A read that fails waits a second and is made again from the last index, at the same `Address`, which misses nothing,
  since each answer holds the state; an index that goes backwards resyncs each watch of the loop. A record watch
  delivers each written record at its own revision, and a deletion at the answer's index, or one resync when an
  answer's changes can't be ordered so; a record, or a leader, past its deadline leaves the watch's view at that
  deadline on the host's clock. The watches of one key or prefix cost Consul one waiting read however many they are, a
  watch that reads slowly takes the latest answer when it next waits, and the read ends with the loop's last watch.

An operation that reads, then writes, tries again when another writer changed what it read, up to
`MaxConflictAttempts` times, 8 by default, each time after a random delay of up to 10 ms, doubled after each try, at
most 200 ms; then it fails as `unavailable`, with nothing written.

A counter, a sequence or a topic that several provider instances write takes turns: a transaction that lost three
tries locks a turn key with a session of the provider's own, of 10 seconds, with the `delete` behavior and no lock
delay, and writes, while the other instances' transactions, which hold only while nobody holds the turn, wait for it.
So a hot counter, sequence or topic neither fails its callers for contention alone nor starves a node. A wait for a
turn lasts at most `RequestTimeout`, then fails as `unavailable`, with nothing written, and an instance that dies
holding a turn holds the others up for about 20 seconds, until Consul ends its session. `MaxConflictAttempts` of 3 or
less turns this off.
[ADR-1064](https://github.com/NCodeGroup/Coordination/blob/main/docs/decisions/1064-the-consul-providers-counters-sequences-and-topics-share-a-transaction-per-provider-and-providers-that-contend-take-turns.md)
says why.

An increment, a sequence's next number or reservation, or a publish canceled while it waits writes nothing. One
canceled while its transaction runs ends its own wait only, since the transaction carries other callers' calls too, so
it may have been written.

A time to live is a deadline on the host's clock, and a sweep deletes what is past it every `SweepInterval`, 5 seconds
by default, or never with `Timeout.InfiniteTimeSpan`, which a large cluster sets on most nodes. Each sweep reads which
keyspaces have held a key with a time to live and lists the expiry index of each, a request for each keyspace even when
no key has expired; each key past its deadline then costs a read of its own, eight at once, and its delete shares a
transaction with up to 31 others. The expired members of a set share a read of the set's key, made again after each
transaction of their bucket, and their deletes lower the set's count in the same transaction.

## Logging

Event ids 6000 to 6999: 6001 and 6003, Warning, when the expiry sweep or its pass of a keyspace fails, and 6002 and
6004, Error, when they fail unexpectedly; 6005, Warning, when the sweep finds a set's key holding a value the provider
didn't write, and deletes the set's expired members without lowering its count; 6006, Warning, when a watch's or a
subscription's read fails, before it reads again.
