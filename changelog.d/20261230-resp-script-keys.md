### Changed

- A RESP server user limited by key patterns needs the pattern `~{ncode-coordination:probe}`, which the startup probe's scripts declare; without it, the host's start fails as `access-denied` ([#243](https://github.com/NCodeGroup/Coordination/issues/243), [ADR-1071](docs/decisions/1071-every-resp-script-declares-a-key.md)).
- The RESP provider's error for a probe script the server refuses names Garnet's `--lua --lua-transaction-mode` only under the Garnet profile, and its probe errors no longer end in two periods ([#243](https://github.com/NCodeGroup/Coordination/issues/243)).

### Fixed

- The RESP provider starts on a service that refuses a Lua script that declares no key, such as Amazon ElastiCache Serverless for Valkey: the startup probe's scripts declare the key `{ncode-coordination:probe}`, which they never read or write, and every script the provider runs declares at least one key ([#243](https://github.com/NCodeGroup/Coordination/issues/243), [ADR-1071](docs/decisions/1071-every-resp-script-declares-a-key.md)).
