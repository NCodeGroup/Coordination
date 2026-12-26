# Composition

How an application composes NCode.Coordination: the builder, the providers it registers, the bindings from keyspaces to
providers, the requirements checked at startup, and the host. It is one of the concept pages of the
[architecture](../architecture.md).

## The Builder

A host calls `services.AddCoordination(coordination => …)` and receives an `ICoordinationBuilder`. The builder has five
calls, and each returns the builder so calls chain:

| Call | What it does |
|---|---|
| `AddProvider` | Adds a provider, created from the application's services when the composition is first needed. |
| `Bind` | Binds a provider to primitives, for every keyspace or for one keyspace and the keyspaces under it. |
| `Require` | Declares what a feature requires, which the composition checks when the application starts. |
| `Define` | Defines a guarantee the application defines beyond the built-in ones and the providers' own. |
| `UseSingleNode` | Declares every caller to be in this process, so a provider that keeps `consistency.linearizable-within-process` meets a requirement of `consistency.linearizable-until-failover` or `consistency.linearizable-across-failover`. No other guarantee is relaxed. |

A provider's configurator is an extension of the builder in the provider's own package: `AddInProcessProvider`,
`AddRespProvider`, `AddPostgreSqlProvider`, `AddEtcdProvider` and `AddConsulProvider`. `ICoordinationBuilder` and
`ICoordinationProvider` use only BCL types, so the abstractions need no dependency injection package. This example
registers two providers, binds one to every primitive it supports and the other to the `billing` keyspace and the
keyspaces under it:

```csharp
builder.Services.AddCoordination(coordination => coordination
    .AddRespProvider(resp => resp.Configuration = "valkey.internal:6379,ssl=true,password=...")
    .AddPostgreSqlProvider(postgresql => postgresql.ConnectionString =
        "Host=db.internal;Database=app;Username=coordination;Password=...;SSL Mode=VerifyFull")
    .Bind(new ProviderBinding(RespCoordinationBuilderExtensions.ProviderName))
    .Bind(new ProviderBinding(PostgreSqlCoordinationBuilderExtensions.ProviderName)
    {
        Keyspace = new Keyspace("billing"),
    }));
```

## Providers

`AddProvider` takes a `Func<IServiceProvider, ICoordinationProvider>`. The composition calls it once, when the
composition is first needed, and the provider resolves what it needs from that `IServiceProvider`. The composition owns
the providers it creates and disposes each one when the host stops, asynchronously when it can. It disposes every
provider it created, also when the composition failed after creating them. A provider whose disposal throws doesn't stop
the others from being disposed; the exception is rethrown once every provider is disposed, as an `AggregateException`
when several throw. What a provider is, declares and implements is on the [providers](providers.md) page.

## Bindings

A binding is `new ProviderBinding(providerName, primitives) { Keyspace = … }`. It names a provider, optionally lists
primitives, and optionally has a keyspace:

- With no primitives listed, the binding covers every primitive the provider supports. A binding lists each primitive
  once.
- A binding that lists a primitive its provider declares unsupported fails the start, and the failure gives the
  provider's reason.
- The keyspace covers itself and every keyspace of the same cluster whose segments start with its segments. A binding
  without a keyspace covers every keyspace.
- A key resolves to the binding of its primitive with the longest covering keyspace, and otherwise to the binding
  without a keyspace, which is the default binding. Nesting is allowed, and the most specific binding wins, so a host
  moves one cell or tenant to another server by binding that keyspace.
- Two bindings of one primitive with equal keyspaces, or both without one, overlap, and the overlap fails the start.
- A call whose key no binding covers throws a `CoordinationException` coded `unsupported`. Its message names the
  primitive and the cluster, never the keyspace's segments.

## Requirements

A feature declares what it relies on with `Require`, or with `RequireRecipe` for a [recipe](recipes.md): a primitive and
the [guarantees](guarantees.md) it must keep. A requirement without a keyspace is checked against the default binding
only, and a requirement with a keyspace is checked against the binding that serves it. A requirement no binding serves
is a gap, and a requirement a binding serves without keeping its guarantees is unmet; each fails the start. The
guarantees, declarations and requirements are checked as one set, so the failure lists every problem at once:

```csharp
builder.Services.AddCoordination(coordination => coordination
    .AddRespProvider(resp => resp.Configuration = "valkey.internal:6379,ssl=true")
    .Bind(new ProviderBinding(RespCoordinationBuilderExtensions.ProviderName))
    .RequireRecipe(CoordinationRecipes.Lock, "invoicing"));
```

## Starting the Host

The composition validates the guarantees, declarations, bindings and requirements as one set. It throws one
`CoordinationCompositionException` whose `Failures` lists every problem in registration order. A hosted lifecycle
service throws it from its starting step, which runs before any hosted service starts. A guarantee that a declaration,
an implication or a requirement names and the registry doesn't define is one of the failures, and a guarantee name
defined twice with different meanings is another; two definitions that agree count as one.

Once the composition is valid, the startup check calls each provider's `ProbeAsync` in registration order, so a provider
checks its server's vendor, version and the settings it can see against what it declares. An invalid composition probes
no server, and a probe's exception stops the start as it is. A provider factory's exception stops the composition and is
rethrown as it was thrown.

Outside a host, the exception is thrown the first time a primitive service resolves a binding, and nothing probes the
providers. A failed composition stays failed for the life of the container.

## Routed Services

Each primitive is an interface with one canonical implementation registered in dependency injection, named
`Default<Name>`, such as `DefaultLeaseService`. The implementation resolves the binding for the key's keyspace and calls
the provider's implementation of the primitive. A provider exposes its implementations only through
`ICoordinationProvider.GetPrimitiveService`, never through dependency injection.

Every operation is traced and measured as [the metrics catalog](../metrics.md) lists. The meter and the activity source
are both named `NCode.Coordination`, and no key, segment, value, payload or exception message is recorded, because a
keyspace carries tenant segments that a span or a metric would leak.

## Related Decisions

- [ADR-1002](../decisions/1002-primitives-declare-guarantees-and-the-composition-refuses-a-requirement-no-provider-meets.md):
  Primitives declare guarantees, and the composition refuses a requirement no provider meets
- [ADR-1016](../decisions/1016-a-host-binds-providers-by-primitive-and-keyspace-and-its-start-fails-on-every-requirement-a-binding-cannot-keep.md):
  A host binds providers by primitive and keyspace, and its start fails on every requirement a binding cannot keep
- [ADR-1020](../decisions/1020-recipes-use-only-the-primitives-contracts-declare-the-guarantees-they-rely-on-and-wait-on-releases-and-watches.md):
  Recipes use only the primitives' contracts, declare the guarantees they rely on, and wait on releases and watches
- [ADR-1021](../decisions/1021-a-host-holds-one-session-for-its-lifetime-joins-its-membership-with-it-and-closes-it-as-it-stops.md):
  A host holds one session for its lifetime, joins its membership with it, and closes it as it stops
