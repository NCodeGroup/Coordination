# NCode.Coordination.Hosting

The hosting of [NCode.Coordination](https://github.com/NCodeGroup/Coordination): a node that holds a session for as
long as its host runs and joins its cluster's membership with it.

## Adding it

```csharp
builder.Services.AddCoordinationHosting(builder.Configuration.GetSection(CoordinationHostOptions.SectionName));
builder.Services.AddCoordination(coordination => coordination
    .AddRespProvider(resp => resp.Configuration = "valkey.internal:6379,ssl=true")
    .Bind(new ProviderBinding(RespCoordinationBuilderExtensions.ProviderName))
    .RequireHostSession());
builder.Services.AddHealthChecks().AddCoordinationCheck();
```

The `Coordination:Host` section, or the options set in code, name the node's cluster, node id and address, and the
host refuses to start with options that aren't valid. Once the composition's requirements pass, the host opens its
session without holding up its start, joins its cluster's membership group, renews the session on its own clock and
opens a new one at once when it is lost. Once every hosted service has stopped, the host closes the session, which
releases every lease and membership entry bound to it.

`RequireHostSession` fails the start when no binding keeps sessions, and `AddCoordinationCheck` reports the host not
ready while it holds no session.

## Using the session

```csharp
var sessions = host.Services.GetRequiredService<IHostSessionService>();
var session = await sessions.WaitForSessionAsync(cancellationToken);
var terms = LeaseTerms.ForSession(session.Id);
```

A lease bound to the session ends with it; `session.Ended` is a token that is cancelled when it does.

The repository's [README](https://github.com/NCodeGroup/Coordination#readme) has a quick start and the usage of each
part.
