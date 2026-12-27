<!-- template:readme-header -->
<p align="center">
  <img src="NCodeGroup.png" alt="NCode Group" width="96" height="96">
</p>

<h1 align="center">NCode.Coordination</h1>

<p align="center">
  Coordination for the nodes of a cluster: sessions, leases, records, counters and notifications over interchangeable providers with declared guarantees.
</p>

<p align="center">
  <a href="https://www.nuget.org/packages/NCode.Coordination/"><img alt="NuGet version" src="https://img.shields.io/nuget/v/NCode.Coordination?logo=nuget"></a>
  <a href="https://www.nuget.org/packages/NCode.Coordination/"><img alt="NuGet downloads" src="https://img.shields.io/nuget/dt/NCode.Coordination?logo=nuget"></a>
  <a href="https://github.com/NCodeGroup/Coordination/actions/workflows/ci.yml?query=branch%3Amain"><img alt="CI" src="https://github.com/NCodeGroup/Coordination/actions/workflows/ci.yml/badge.svg?branch=main"></a>
  <a href="https://www.nuget.org/packages/NCode.Coordination#supportedframeworks-body-tab"><img alt="Target framework" src="https://img.shields.io/badge/dynamic/xml?url=https%3A%2F%2Fraw.githubusercontent.com%2FNCodeGroup%2FCoordination%2Fmain%2Fsrc%2FNCode.Coordination%2FNCode.Coordination.csproj&query=%2F%2FTargetFramework%20%7C%20%2F%2FTargetFrameworks&label=target&logo=dotnet&color=512BD4"></a>
  <a href="LICENSE.txt"><img alt="License" src="https://img.shields.io/github/license/NCodeGroup/Coordination"></a>
  <a href="https://scorecard.dev/viewer/?uri=github.com/NCodeGroup/Coordination"><img alt="OpenSSF Scorecard" src="https://api.scorecard.dev/projects/github.com/NCodeGroup/Coordination/badge"></a>
</p>
<!-- /template:readme-header -->

Coordination for the nodes of a cluster, for .NET: who is alive, who owns what, what happened once, what changed, and
how much was used. One programming model over interchangeable providers, each speaking a standard protocol, each
declaring the guarantees it keeps and proving them against one conformance kit.

NCode.Coordination is not a database, a cache or a message broker. It holds the small, often short-lived state that
the nodes of one deployment must agree on, and leaves durable data to a database and durable messaging to a broker.

| Primitive             | Answers                                                          | Familiar from                               |
| --------------------- | ---------------------------------------------------------------- | ------------------------------------------- |
| Sessions & membership | Which nodes are alive, where they are, and what dies with a node | ZooKeeper sessions, Consul catalog, Orleans |
| Partition ownership   | Which node owns each partition of a workload                     | Akka cluster sharding, rendezvous hashing   |
| Leases & semaphores   | Who owns a resource now, proven by a fencing token               | Chubby locks, etcd leases                   |
| Elections & claims    | Which node leads a role, or runs this interval's pass            | Akka cluster singleton, ZooKeeper recipes   |
| Records               | A small versioned value, changed by compare-and-swap             | etcd revisions, Consul modify index         |
| Transactions          | Several records changed together, on conditions                  | etcd transactions, ZooKeeper multi          |
| Sequences             | Unique, increasing numbers across the cluster                    | ZooKeeper sequential nodes                  |
| Occurrences           | Whether something already happened, at most once                 | Replay caches                               |
| Sets                  | Which members belong to a key, each with its own expiry          | Secondary indexes                           |
| Counters              | How much was used in a window, checked against limits            | Rate limiters                               |
| Notifications         | What changed, with an explicit signal when a node missed it      | etcd watches, ZooKeeper watches             |

The [documentation site](https://coordination.ncode.io/) says why a cluster needs coordination and has a quick start.
The design is in [docs/designs/coordination.md](docs/designs/coordination.md). NCode.Coordination is an original
work, derived from no other project; [ORIGINALITY.md](ORIGINALITY.md) says how it stays one.

Issues and discussion are welcome, and code is by invitation while the design settles, as [CONTRIBUTING.md](CONTRIBUTING.md) says.

## Installation

Add the package to a project:

```shell
dotnet add package NCode.Coordination
```

A cluster's nodes share a server through a provider. Add the package of the one whose server the cluster already
runs:

| Provider | Package | Server | Profiles |
| --- | --- | --- | --- |
| RESP | NCode.Coordination.Resp | Valkey 7.2 or later, or Garnet | Valkey and Garnet |
| PostgreSQL | NCode.Coordination.PostgreSql | PostgreSQL 15 or later | `postgresql-standalone`, `postgresql-asynchronous`, `postgresql-synchronous` |
| etcd | NCode.Coordination.Etcd | etcd 3.5 or later | `etcd-cluster`, `etcd-single-member` |
| Consul | NCode.Coordination.Consul | Consul, through its HTTP API | `consul-cluster`, `consul-single-server` |

RESP and PostgreSQL declare `consistency.linearizable-until-failover`; the `etcd-cluster` and `consul-cluster`
profiles declare `consistency.linearizable-across-failover`. The Consul provider serves every primitive but
transactions. [Guarantees and Requirements](docs/architecture/guarantees.md) lists what each provider declares.

Add NCode.Coordination.Hosting for a node that holds a session and joins its cluster's membership for as long as it
runs.

```shell
dotnet add package NCode.Coordination.Resp
# or NCode.Coordination.PostgreSql, NCode.Coordination.Etcd or NCode.Coordination.Consul
dotnet add package NCode.Coordination.Hosting
```

## Quick start

Compose coordination on a host with the in-process provider, which keeps every primitive in the process's memory, for
one node or a test, and take a lease on a resource:

```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NCode.Coordination;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddCoordination(coordination => coordination
    .AddInProcessProvider()
    .Bind(new ProviderBinding(InProcessCoordinationBuilderExtensions.ProviderName)));

using var host = builder.Build();
await host.StartAsync();

var leases = host.Services.GetRequiredService<ILeaseService>();
var resource = new Keyspace("orders").CreateKey("invoice-run");
var terms = LeaseTerms.ForTimeToLive(new TimeToLive(TimeSpan.FromSeconds(30)));

var result = await leases.TryAcquireAsync(resource, terms, null, CancellationToken.None);
if (result.IsAcquired)
{
    // Send result.Grant.FencingToken with each write the work makes, so the store refuses a holder whose lease ended.
    await leases.ReleaseAsync(result.Grant, null, CancellationToken.None);
}

await host.StopAsync();
```

The host's start checks every binding and requirement against what each provider declares, and fails with every
problem listed before any hosted service starts.

## Usage

### Bind a provider

A host binds each provider to every primitive it supports, to some of them, or to a keyspace and the keyspaces under
it, and each key goes to the most specific binding:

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

The etcd and Consul providers are added the same way, and each names its provider with a constant:

```csharp
builder.Services.AddCoordination(coordination => coordination
    .AddEtcdProvider(etcd =>
    {
        etcd.Endpoints.Add(new Uri("https://etcd-0.internal:2379"));
        etcd.UserName = "coordinator";
        etcd.Password = "...";
    })
    .AddConsulProvider(consul =>
    {
        consul.Address = new Uri("https://consul.internal:8501");
        consul.Token = "...";
    })
    .Bind(new ProviderBinding(EtcdCoordinationBuilderExtensions.ProviderName))
    .Bind(new ProviderBinding(ConsulCoordinationBuilderExtensions.ProviderName)
    {
        Keyspace = new Keyspace("billing"),
    }));
```

Each provider refuses a connection to a server on another machine that doesn't use TLS, unless the host sets
`AllowUnencryptedConnections`. Each provider's readme says what it keeps and what its server needs:
[NCode.Coordination.Resp](src/NCode.Coordination.Resp/README.md),
[NCode.Coordination.PostgreSql](src/NCode.Coordination.PostgreSql/README.md),
[NCode.Coordination.Etcd](src/NCode.Coordination.Etcd/README.md) and
[NCode.Coordination.Consul](src/NCode.Coordination.Consul/README.md). The `etcd-cluster` profile needs three or more
voting members, and the `consul-cluster` profile three or more servers.

### Require what a feature relies on

A recipe names the primitives and guarantees it relies on. Require it, and the host's start fails when the binding
can't keep them:

```csharp
builder.Services.AddCoordination(coordination => coordination
    .AddRespProvider(resp => resp.Configuration = "valkey.internal:6379,ssl=true")
    .Bind(new ProviderBinding(RespCoordinationBuilderExtensions.ProviderName))
    .RequireRecipe(CoordinationRecipes.Lock, "invoicing"));
```

```csharp
var locks = host.Services.GetRequiredService<ILockService>();
var grant = await locks.AcquireAsync(resource, terms, null, cancellationToken);
```

`AcquireAsync` waits until the lock is free, and returns null once the session its terms bind it to has ended.
`CoordinationRecipes` lists every recipe: locks, read-write locks, barriers, singletons, partition ownership,
single-flight, fixed-window, sliding-window and token-bucket rate limiters, and cache invalidation.

### Run a node

NCode.Coordination.Hosting holds a session for the node's lifetime and joins its cluster's membership with it:

```csharp
builder.Services.AddCoordinationHosting(builder.Configuration.GetSection(CoordinationHostOptions.SectionName));
builder.Services.AddCoordination(coordination => coordination
    .AddRespProvider(resp => resp.Configuration = "valkey.internal:6379,ssl=true")
    .Bind(new ProviderBinding(RespCoordinationBuilderExtensions.ProviderName))
    .RequireHostSession());
```

```csharp
var sessions = host.Services.GetRequiredService<IHostSessionService>();
var session = await sessions.WaitForSessionAsync(cancellationToken);
var terms = LeaseTerms.ForSession(session.Id);
```

The `Coordination:Host` section names the node's cluster and node id, and the host refuses to start with options that
aren't valid. A lease bound to the session ends with it, when the node stops or loses its session.

### Check a provider with the conformance kit

NCode.Coordination.Testing holds a contract suite for each primitive. A provider's xUnit tests derive a sealed class from
each suite and give it the provider, and, where they can, a way to advance its clock and to drop its connections. The
four providers' test projects do so, as these classes of the lease suite show:

```csharp
public sealed class ValkeyLeaseContractTests(RespServers servers) : LeaseContractTests
{
    protected override ValueTask<ConformanceTarget> CreateTargetAsync(CancellationToken cancellationToken) =>
        RespConformance.CreateTargetAsync(servers.Valkey, RespProfiles.Valkey, cancellationToken);
}

public sealed class PostgreSql19LeaseContractTests(PgServers servers) : LeaseContractTests
{
    protected override ValueTask<ConformanceTarget> CreateTargetAsync(CancellationToken cancellationToken) =>
        PgConformance.CreateTargetAsync(servers.PostgreSql19, PostgreSqlProfiles.Standalone, cancellationToken);
}

public sealed class Etcd37LeaseContractTests(EtcdServers servers) : LeaseContractTests
{
    protected override ValueTask<ConformanceTarget> CreateTargetAsync(CancellationToken cancellationToken) =>
        EtcdConformance.CreateClusterTargetAsync(servers, EtcdImages.Release37, cancellationToken);
}

public sealed class Consul21LeaseContractTests(ConsulServers servers) : LeaseContractTests
{
    protected override ValueTask<ConformanceTarget> CreateTargetAsync(CancellationToken cancellationToken) =>
        ConsulConformance.CreateClusterTargetAsync(servers, ConsulImages.Release21, cancellationToken);
}
```

Each is in its provider's test project, beside the classes of the other suites and servers, and builds its target in
the project's `RespConformance`, `PgConformance`, `EtcdConformance` or `ConsulConformance` class:
[ValkeyLeaseContractTests](tests/NCode.Coordination.Resp.Tests/Conformance/ValkeyLeaseContractTests.cs),
[PostgreSql19LeaseContractTests](tests/NCode.Coordination.PostgreSql.Tests/Conformance/PostgreSql19LeaseContractTests.cs),
[Etcd37LeaseContractTests](tests/NCode.Coordination.Etcd.Tests/Conformance/Etcd37LeaseContractTests.cs) and
[Consul21LeaseContractTests](tests/NCode.Coordination.Consul.Tests/Conformance/Consul21LeaseContractTests.cs).

## Development

The quickest way to start is the dev container: open the repository in a GitHub Codespace, or in VS Code with the Dev Containers extension, and [.devcontainer/devcontainer.json](.devcontainer/devcontainer.json) installs PowerShell 7 and the project's tools and packages, so the commands below run as they are. [CONTRIBUTING.md](CONTRIBUTING.md) says what to install without it.

Run from the repository root in PowerShell 7.6 or later:

| Task | Command |
|---|---|
| Build | `dotnet build` |
| Test | `dotnet test` |

## AI-Assisted Workflow

This repository is set up for plan-then-execute coding: Claude Opus plans each change into `PLAN.md`, a cheaper model executes it one verified step at a time, and any step that needs a decision goes back to Opus. [AGENTS.md](AGENTS.md) is the index of the instructions every agent follows.

Work in Claude Code or GitHub Copilot, and switch whenever you like: both have the same commands, and `PLAN.md` is the only state they share, so one can plan and the other execute. Each bills its own subscription.

| Tool | Plan | Execute | Re-plan one step | Review | Land, then finish |
|---|---|---|---|---|---|
| Claude Code | `/plan-feature <what to build>` (or `/plan-bugfix`, `/plan-refactor`, `/plan-tests`, …), or `/plan-issue #42` for an issue, then review `PLAN.md` | `/orchestrate-plan` | `/replan-step N` | `/review-plan-diff` | `/ship-plan`, then `/finish-plan` |
| Copilot Chat in VS Code | The Copilot Planner agent on Opus, or `/plan-feature` or `/plan-issue #42` | Run all steps with subagents, or Execute next step | Re-plan with the planner | Review the work | `/ship-plan`, then `/finish-plan` |
| Copilot CLI | `copilot --model claude-opus-5.5`, then `/plan-feature` or `/plan-issue #42` | `/model claude-sonnet-5.5`, then `/orchestrate-plan` | `/replan-step N` | `/review-plan-diff` | `/ship-plan`, then `/finish-plan` |

In Claude Code, plan in Accept edits mode and execute in Auto. For the rare plan that needs the deepest thinking, `/plan-fable <request>` plans on Fable, and `/orchestrate-plan` executes it as it does any plan; `/replan-fable N` re-plans a step on Fable once Opus re-planned it twice without success.

Each plan gets its own git worktree under `.claude/worktrees/`, in every tool, so several sessions can work on different plans at once.

The workflow files come from a Copier template, which owns them: never edit `.template/`, `.template-version`, `.githooks/pre-push`, `.github/instructions/project-template.instructions.md`, `.copier-answers.yml`, `CLAUDE.md` or the commands, agents and skills the template generates. To change how agents work here, edit `AGENTS.md` or a file it lists. To pull in template improvements, run `.\.template\Update-Project.ps1`: it updates itself, replaces the template's files, merges template changes into the shared settings files, and never touches `AGENTS.md`, and in this README and the packages' readmes renders again only the blocks between `<!-- template:<name> -->` and `<!-- /template:<name> -->` markers, such as the header and the `## Project` list, from the answers: change them with `.\.template\Update-Project.ps1 -Data`, never by editing inside the markers. To plan the update first, with a trial run, the project files that need changing and the checks, run `/plan-template-update`. The weekly `template-update` workflow opens an issue, labeled `template-update`, when a newer template version is out, and closes it once the project has updated; `/plan-issue` plans it.

## Project

<!-- template:readme-project -->
- [Issues](https://github.com/NCodeGroup/Coordination/issues): report a bug or ask for a feature.
- [CONTRIBUTING.md](CONTRIBUTING.md): how to set up, build, test and propose a change.
- [SECURITY.md](SECURITY.md): how to report a vulnerability privately.
- [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md), [GOVERNANCE.md](GOVERNANCE.md) and [ROADMAP.md](ROADMAP.md): how we work together, who decides, and where the project is going.
- [docs/architecture.md](docs/architecture.md) and [docs/assurance-case.md](docs/assurance-case.md): how the project is built, and why it meets its security requirements.
- [docs/decisions/](docs/decisions/README.md): the decisions behind the design, the project's and the template's.
- [docs/replies.md](docs/replies.md): the replies the maintainers post to people outside the project.
- [CHANGELOG.md](CHANGELOG.md): in the Keep a Changelog format, what the product does until its first stable release, and what changed in each release from then on.
- [LICENSE.txt](LICENSE.txt): the license.
<!-- /template:readme-project -->

## License

NCode.Coordination is licensed under the [Apache License 2.0](LICENSE.txt).
