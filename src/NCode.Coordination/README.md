<!-- template:package-header -->
# NCode.Coordination

[![CI](https://github.com/NCodeGroup/Coordination/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/NCodeGroup/Coordination/actions/workflows/ci.yml?query=branch%3Amain) [![Target framework](https://img.shields.io/badge/dynamic/xml?url=https%3A%2F%2Fraw.githubusercontent.com%2FNCodeGroup%2FCoordination%2Fmain%2Fsrc%2FNCode.Coordination%2FNCode.Coordination.csproj&query=%2F%2FTargetFramework%20%7C%20%2F%2FTargetFrameworks&label=target&logo=dotnet&color=512BD4)](https://www.nuget.org/packages/NCode.Coordination#supportedframeworks-body-tab) [![License](https://img.shields.io/github/license/NCodeGroup/Coordination)](https://github.com/NCodeGroup/Coordination/blob/main/LICENSE.txt)
<!-- /template:package-header -->

The composition, recipes and in-process provider of [NCode.Coordination](https://github.com/NCodeGroup/Coordination):
coordination for the nodes of a cluster, for .NET, over interchangeable providers that each declare the guarantees they
keep.

## Adding it

```csharp
services.AddCoordination(coordination => coordination
    .AddInProcessProvider()
    .Bind(new ProviderBinding(InProcessCoordinationBuilderExtensions.ProviderName)));
```

A host registers providers on one builder with `AddCoordination` and binds each to every primitive it supports, to
some of them, or to a keyspace and the keyspaces under it. When the host starts, every binding and requirement is
checked against what each provider declares, and the start fails with every problem listed. Consumers resolve each
primitive's interface, such as `ILeaseService` or `IRecordService`, from dependency injection.

The in-process provider keeps every primitive in the process's memory, for one node or a test. A cluster's nodes share
a server through NCode.Coordination.Resp, for Valkey or Garnet, NCode.Coordination.PostgreSql, NCode.Coordination.Etcd
or NCode.Coordination.Consul.

## Recipes

Locks, read-write locks, barriers, singletons, partition ownership, single-flight, fixed-window, sliding-window and
token-bucket rate limiters, and cache invalidation, each built only on the primitives' contracts and required with
`RequireRecipe`, which checks what it relies on when the host starts.

The repository's [README](https://github.com/NCodeGroup/Coordination#readme) has a quick start and the usage of each
part.

## Logging

The recipes log, at `Warning`, each failure that they go on from, with an event id from the band of 1000 to 1999, as
[ADR-1062](https://github.com/NCodeGroup/Coordination/blob/main/docs/decisions/1062-the-recipes-log-a-lease-or-leadership-they-could-not-give-back-or-watch-with-ids-from-the-core-band.md)
says: 1001 when a read-write lock or single-flight can't give back a lease, which then ends with its time to live or
its session, 1002 when a singleton can't give up its leadership, which then ends with its session, and 1003 when a
singleton's watch of its leadership fails, which cancels its work and has it campaign again. Each entry carries the
failure as its exception, and none names a key or a role, since they can name a tenant. A host that registers no
logging gets none.
