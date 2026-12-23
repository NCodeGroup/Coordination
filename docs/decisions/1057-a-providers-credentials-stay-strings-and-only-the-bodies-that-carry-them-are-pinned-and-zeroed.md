# 1057. A provider's credentials stay strings, and only the bodies that carry them are pinned and zeroed

- **Status:** Accepted
- **Date:** 2026-12-23
- **Deciders:** NCode Group
- **Supersedes:** project-template ADR-0156 rules 6 and 7

## Context

The project template's
[ADR-0156](project-template/0156-byte-arrays-are-the-exception-and-secrets-live-in-pinned-pooled-buffers.md) rules 6
and 7 keep secret text out of a `string` and hold a secret in a field only in a sealed disposable type that owns one
sensitive buffer. A .NET `string` can't be zeroed, so a secret kept as one stays in memory until the garbage
collector reuses it.

Each provider takes its server's credentials from its options, which a host binds from its configuration as
strings: `EtcdProviderOptions.Password`, `ConsulProviderOptions.Token`, the password inside
`RespProviderOptions.Configuration`, which StackExchange.Redis parses, and the password inside
`PostgreSqlProviderOptions.ConnectionString`, which Npgsql parses. The etcd provider authenticates with its password
and sends the token that etcd answers with on every request, and the Consul provider sends its token on every
request, each as a header's value, which `HttpRequestMessage` takes as a `string`.

## Decision

A provider's credentials stay strings for the provider's lifetime, short of rules 6 and 7 of ADR-0156, and only the
request and answer bodies that a provider builds or reads with a credential live in pinned buffers that are zeroed
once used.

1. **Options.** A password or a token arrives as a public option's `string`, or inside the configuration or
   connection string that the provider's client takes, and stays one.
2. **Headers.** A token that travels on each request, etcd's or Consul's, is a header's `string` value.
3. **Bodies.** A body that the provider writes with a credential, such as etcd's authentication request, which holds
   the password, and an answer that it reads with one, such as etcd's answer, which holds the token, lives in a
   pinned buffer that its one owner zeroes once the request is sent or the token is read.
4. **Every provider.** A provider added later follows the same rule.

## Options considered

- **A secret type in the options, such as a disposable buffer of bytes.** Rejected: a host binds its options from
  configuration, which holds strings, and the RESP and PostgreSQL clients take their passwords inside a string, so
  the secret is a string before the provider sees it.
- **Authenticating for each request instead of holding etcd's token.** Rejected: every request would pay a second
  round trip, and the token would still travel as a header's string.
- **Strings, with pinned and zeroed bodies.** Chosen: the copies that the provider makes itself stay out of memory
  the garbage collector moves, and the limit is named once for every provider.

## Consequences

- A dump of a host's memory can hold a provider's password or token, as ADR-0156 rule 9 says of any secret in a
  process, here also in memory that the garbage collector moves.
- A review reads a credential kept as a string as this decided limit, not a defect.
- The override is listed in `AGENTS.md` beside [ADR-1054](1054-a-provider-refuses-a-connection-without-tls-unless-its-endpoints-are-local-or-the-host-allows-it.md)'s,
  as the template's [ADR-0001](project-template/0001-conventions-and-lessons-live-in-the-repository.md) asks of a
  project that decides against a template record.
- You chose wrong if a provider's client comes to take a credential in a buffer of its own and the provider still
  passes it a string.

## References

- [ADR-0156](project-template/0156-byte-arrays-are-the-exception-and-secrets-live-in-pinned-pooled-buffers.md): Byte
  arrays are the exception, and secrets live in pinned, pooled buffers zeroed on dispose
- [ADR-0001](project-template/0001-conventions-and-lessons-live-in-the-repository.md): Conventions and lessons live
  in the repository, not in volatile memory
- [ADR-1054](1054-a-provider-refuses-a-connection-without-tls-unless-its-endpoints-are-local-or-the-host-allows-it.md):
  A provider refuses a connection without TLS unless its endpoints are local or the host allows it
- [#136](https://github.com/NCodeGroup/Coordination/issues/136)
