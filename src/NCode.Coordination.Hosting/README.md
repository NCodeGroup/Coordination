<!-- template:package-header -->
# NCode.Coordination.Hosting

[![CI](https://github.com/NCodeGroup/Coordination/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/NCodeGroup/Coordination/actions/workflows/ci.yml?query=branch%3Amain) [![Target framework](https://img.shields.io/badge/dynamic/xml?url=https%3A%2F%2Fraw.githubusercontent.com%2FNCodeGroup%2FCoordination%2Fmain%2Fsrc%2FNCode.Coordination.Hosting%2FNCode.Coordination.Hosting.csproj&query=%2F%2FTargetFramework%20%7C%20%2F%2FTargetFrameworks&label=target&logo=dotnet&color=512BD4)](https://www.nuget.org/packages/NCode.Coordination.Hosting#supportedframeworks-body-tab) [![License](https://img.shields.io/github/license/NCodeGroup/Coordination)](https://github.com/NCodeGroup/Coordination/blob/main/LICENSE.txt)
<!-- /template:package-header -->

The hosting of [NCode.Coordination](https://github.com/NCodeGroup/Coordination): a node that holds a session for as
long as its host runs and joins its cluster's membership with it.

```sh
dotnet add package NCode.Coordination.Hosting
```

It adds to `NCode.Coordination` and a provider's package, which a host installs besides it.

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

## Learn more

- [Session guide](https://coordination.ncode.io/guides/session/): what a session is and what ends with it.
- [Membership guide](https://coordination.ncode.io/guides/membership/): how a node joins its group and how the others see it.
- [Quick start](https://coordination.ncode.io/start/quick-start/): coordination in a host, in a few lines.
