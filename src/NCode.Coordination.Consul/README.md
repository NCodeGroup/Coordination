<!-- template:package-header -->
# NCode.Coordination.Consul

[![CI](https://github.com/NCodeGroup/Coordination/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/NCodeGroup/Coordination/actions/workflows/ci.yml?query=branch%3Amain) [![Target framework](https://img.shields.io/badge/dynamic/xml?url=https%3A%2F%2Fraw.githubusercontent.com%2FNCodeGroup%2FCoordination%2Fmain%2Fsrc%2FNCode.Coordination.Consul%2FNCode.Coordination.Consul.csproj&query=%2F%2FTargetFramework%20%7C%20%2F%2FTargetFrameworks&label=target&logo=dotnet&color=512BD4)](https://www.nuget.org/packages/NCode.Coordination.Consul#supportedframeworks-body-tab) [![License](https://img.shields.io/github/license/NCodeGroup/Coordination)](https://github.com/NCodeGroup/Coordination/blob/main/LICENSE.txt)
<!-- /template:package-header -->

The Consul provider of [NCode.Coordination](https://github.com/NCodeGroup/Coordination): coordination over Consul
2.0 or later, through requests of its own to Consul's HTTP API.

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

The provider serves occurrences, counters, sequences, sets and records. It declares transactions unsupported, since
Consul's transactions compare no values and have no else branch; each other primitive arrives with its story under
[#77](https://github.com/NCodeGroup/Coordination/issues/77), and until then the provider declares it unsupported. Each
served primitive declares the profile's consistency and durability, each but sequences `expiry.caller-clock`, and
counters `atomicity.across-partitions`.

- **Occurrences**: one transaction that creates the key only when it is absent; a key past its deadline is replaced.
- **Counters**: an increment reads the counter, then writes the sum in a transaction that holds only while no other
  writer changed it; its time to live applies when it creates the counter. A batch of up to 16 reads its counters at
  once and writes them in one transaction.
- **Sequences**: next and reserve read, then write the last number handed out the same way; a sequence never expires.
- **Sets**: each member is a key of its own with its own time to live, and the set's key holds its number of members,
  so a set holds at most 10,000 live members. An add to a set of 10,000 members reads every member, which
  `MaxResponseBytes` must hold, and makes room by deleting one past its deadline.
- **Records**: a record is a key whose modify index is its revision. A create is one transaction that writes the key
  only when it is absent, and replaces one past its deadline; a read is one consistent read; a compare-and-swap, a
  compare-and-delete and a take read the record, then write or delete it in a transaction that holds only while its
  index is unchanged. A listing's page reads every record under the prefix in one consistent read, which
  `MaxResponseBytes` must hold, orders them by the digests of their paths, and gives a continuation token of 43
  characters and a revision no lower than any record it lists. A record bound to a session fails as `unsupported`.

An operation that reads, then writes, tries again when another writer changed what it read, up to
`MaxConflictAttempts` times, 8 by default, each time after a random delay of up to 10 ms, doubled after each try, at
most 200 ms; then it fails as `unavailable`, with nothing written.

A time to live is a deadline on the host's clock, and a sweep deletes what is past it every `SweepInterval`, 5 seconds
by default, or never with `Timeout.InfiniteTimeSpan`, which a large cluster sets on most nodes. Each sweep reads which
keyspaces have held a key with a time to live and lists the expiry index of each, a request for each keyspace even when
no key has expired; each key past its deadline then costs a read of its own, eight at once, and its delete shares a
transaction with up to 31 others. The expired members of a set share a read of the set's key, made again after each
transaction of their bucket, and their deletes lower the set's count in the same transaction.

## Logging

Event ids 6000 to 6999: 6001 and 6003, Warning, when the expiry sweep or its pass of a keyspace fails, and 6002 and
6004, Error, when they fail unexpectedly; 6005, Warning, when the sweep finds a set's key holding a value the provider
didn't write, and deletes the set's expired members without lowering its count.
