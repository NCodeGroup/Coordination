# 1071. Every RESP script declares a key

- **Status:** Proposed
- **Date:** 2026-12-30
- **Deciders:** NCode Group

## Context

The RESP provider runs each multi-step operation as one Lua script, and names every key a script touches in its
`KEYS` (ADR-1023 rule 3). Its startup probe runs two scripts that touch no key: one returns the server section of
`INFO`, and one asks `redis.acl_check_cmd` which of the provider's commands the server's user may not run (ADR-1023
rules 9 and 10).

Amazon ElastiCache Serverless for Valkey refuses a script that declares no key, with the error
`ERR Lua scripts without any input keys are not supported.` A probe that declares none fails there, and the
host never starts. Valkey and Garnet run such a script, so the suites in Docker never show the refusal.

The same service refuses `INFO` inside a script, with `ERR This Valkey command is not allowed from script`, and the
client refuses `INFO` as a command of its own unless it is in admin mode, which a host's own connection need not be.
The probe's first script has to learn the server's name and version without either. A script that may not call a
command gets an error reply from `redis.pcall`, which it can read. Valkey's scripts read their own server's name
and version as `server.SERVER_NAME` and `server.VALKEY_VERSION`, and Garnet's, which can call `INFO`, read neither.

A cluster routes a script by the slot of its keys, and refuses one whose keys lie in more than one slot with
`CROSSSLOT`. A server's access control list checks each key a script declares against its user's key patterns
before it runs the script, whether or not the script touches the key: a key the patterns don't cover, for read and
for write, fails the call with `NOPERM`.

## Decision

**Every script the provider runs declares at least one key, and the startup probe's two scripts declare the key
`{ncode-coordination:probe}`, which they never read or write.**

1. **At least one key.** `RespServer.EvaluateAsync` throws `ArgumentException` for a call with no key, so no script
   can reach the server without one. Every other script declares the keys of one keyspace, which lie in one slot.
2. **The probe's key.** The key's hash tag holds a `:`, which no cluster name holds, so no keyspace's key has its
   name. The scripts never create it, so it holds nothing on the server.
3. **Its permission.** A user whose key patterns don't cover the key, for read and for write, fails the start as
   `access-denied` with the server's `NOPERM` error; such a user needs the pattern `~{ncode-coordination:probe}`.
4. **The probe's error.** When the server refuses a probe script, the error quotes the server's message, and names
   Garnet's `--lua --lua-transaction-mode` only under the Garnet profile.
5. **INFO, or the script's own constants.** The first probe script returns the server section of `INFO` when its
   script may run `INFO`. When it may not, it returns the same two fields, `server_name` and `valkey_version`, from
   `server.SERVER_NAME` and `server.VALKEY_VERSION`, so the rest of the probe reads one text on every server. A server
   that exposes neither, and refuses `INFO`, fails the profile check with the name and version it reports.

## Options considered

1. **A key under one of the host's keyspaces.** The probe runs before any primitive and knows no keyspace, and a
   key under one would put the provider's own key among a tenant's state.
2. **Commands instead of scripts.** `INFO` and `ACL` commands could read the version and the user's permissions,
   but the probe would no longer prove that the server runs scripts and lets the user run them, which every
   primitive needs.
3. **No key first, and the key only when the server refuses.** Two paths to test, and the refusal's text differs
   from one service to the next.
4. **A fixed key of the provider's own.** The chosen option: one path on every server, and one key that a user's
   patterns can name.

## Consequences

- The provider starts on a service that refuses a script with no key or `INFO` inside a script, such as ElastiCache
  Serverless. The existing-server suites (ADR-1070) pass there, as the provider's readme records.
- A user limited by key patterns needs `~{ncode-coordination:probe}` beside the patterns of its keyspaces.
- On a cluster, the probe runs on the node that holds the key's slot, not on a node the client picks.
- Under Garnet's transaction mode, the probe locks its key, which nothing else uses.

## References

- ADR-1023: The RESP provider runs each operation as one command or one Lua script, and never as a client-side
  transaction
- ADR-1070: The RESP suites run against an existing server that a variable names, and skip the runs that drop
  connections
- [#243](https://github.com/NCodeGroup/Coordination/issues/243): the run on ElastiCache Serverless that found the
  refusal
