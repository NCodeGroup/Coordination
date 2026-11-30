# 1054. A provider refuses a connection without TLS unless its endpoints are local or the host allows it

- **Status:** Accepted
- **Date:** 2026-11-29
- **Deciders:** NCode Group

## Context

Coordination traffic carries the server's credentials, keys that can name tenants, and owner and fencing tokens. The
design's [Security Analysis](../designs/coordination.md#security-analysis) answers the threat that it is read or
altered on the network with "Providers require TLS outside local development". The RESP provider connects through
StackExchange.Redis
([ADR-1022](1022-the-resp-provider-speaks-through-stackexchange-redis-and-can-share-the-hosts-connection.md)) and
the PostgreSQL provider through Npgsql
([ADR-1031](1031-the-postgresql-provider-speaks-through-npgsql-and-can-share-the-hosts-data-source.md)), each from a
string the host gives or from the host's own connection, and both clients connect without TLS unless their settings
ask for it. A server on the same machine, reached on a loopback address or a Unix-domain socket, has no network
between it and the provider: development machines and the project's test suites run that way.

## Decision

A provider fails the host's start when its connection doesn't use TLS, unless every endpoint the connection names is
local or the host allows an unencrypted connection.

1. **TLS.** A RESP connection uses TLS when its StackExchange.Redis configuration sets `ssl=true`
   (`ConfigurationOptions.Ssl`); a PostgreSQL connection when its Npgsql connection string's `SSL Mode` is
   `Require`, `VerifyCA` or `VerifyFull`.
2. **Local.** An endpoint is local when it is the host name `localhost`, an IPv4 address in 127.0.0.0/8, the IPv6
   address `::1`, or a Unix-domain socket, which a PostgreSQL connection string names as a host that starts with
   `/`. A connection is local only when every endpoint it names is.
3. **The option.** `AllowUnencryptedConnections`, false by default, on `RespProviderOptions` and
   `PostgreSqlProviderOptions`, lets the host connect without TLS to any endpoint, such as inside a network it trusts.
   This overrides the C# conventions' rule that no public API disables a security control: encryption the host's
   network gives, such as a service mesh's mutual TLS or a VPN, is invisible to the provider, and the option is how
   the host says it is there.
4. **Where.** The rule reads the connection's settings: the string the provider is given, or the configuration of the
   host's multiplexer or the connection string of its data source. The RESP provider checks a connection it opens
   before it connects, and the PostgreSQL provider's probe checks before it opens a connection. The refusal is a
   `CoordinationException` coded `unsupported`, with the outcome known, whose message names the setting to change,
   so the host's start fails before any hosted service starts.
5. **Certificates.** The rule asks only that the connection be encrypted. How the server's certificate and name are
   checked is the host's choice in its client's settings, such as `SSL Mode=VerifyFull`.
6. **Every provider.** A provider added later applies the same rule to its own transport.

## Options considered

- **Leave TLS to the host's settings.** Nothing to build, but a missing `ssl=true` or `SSL Mode` sends the
  credentials in clear text without a word, and the design's mitigation holds only on paper.
- **Require TLS for every endpoint.** Every development machine and test suite would need a certificate for a server
  on the same machine, where no network carries the traffic.
- **Warn instead of refusing.** A log entry is easy to miss, and the providers' other startup checks fail closed.
- **Refuse unless local, with no option.** Keeps the C# conventions' rule that no public API disables a security
  control, but a host whose network already encrypts the traffic, such as through a service mesh, could not run the
  providers unless its server also speaks TLS.
- **Refuse unless local or allowed.** Chosen: secure by default, local development needs no certificate, and a host
  that accepts the risk says so in its code, where review sees it.

## Consequences

- A host that reaches a server on another machine without TLS fails at start until it turns TLS on or sets
  `AllowUnencryptedConnections`.
- The rule reads settings, not the network: a name other than `localhost` that resolves to a loopback address counts
  as remote, and a loopback endpoint that a tunnel forwards to another machine counts as local.
- The rule checks the endpoints the settings name, not the nodes a client discovers from them, such as a RESP
  cluster's other nodes, so a local endpoint that leads to nodes on other machines counts as local.
- An encrypted connection that doesn't check the server's certificate can still reach a party that impersonates the
  server; the host's certificate settings close that, and the [assurance case](../assurance-case.md#threat-model)
  keeps it as a remaining risk.
- Outside a host nothing probes the providers, so there only the RESP provider, which checks as it connects, refuses.
- The test suites and benchmarks, which run their servers in Docker on a loopback address, need no option.

## References

- [The design's Security Analysis](../designs/coordination.md#security-analysis)
- [The assurance case](../assurance-case.md#security-requirements), requirement R9
- [ADR-1022](1022-the-resp-provider-speaks-through-stackexchange-redis-and-can-share-the-hosts-connection.md),
  [ADR-1031](1031-the-postgresql-provider-speaks-through-npgsql-and-can-share-the-hosts-data-source.md)
- [#95](https://github.com/NCodeGroup/Coordination/issues/95)
