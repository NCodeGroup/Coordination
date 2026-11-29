# NCode.Coordination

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
a server through NCode.Coordination.Resp, for Valkey or Garnet, or NCode.Coordination.PostgreSql.

## Recipes

Locks, read-write locks, barriers, singletons, partition ownership, single-flight, fixed-window, sliding-window and
token-bucket rate limiters, and cache invalidation, each built only on the primitives' contracts and required with
`RequireRecipe`, which checks what it relies on when the host starts.

The repository's [README](https://github.com/NCodeGroup/Coordination#readme) has a quick start and the usage of each
part.
