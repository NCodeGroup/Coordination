# 1066. A package depends on the Microsoft.Extensions band of its target framework's major, and the build enforces it

- **Status:** Proposed
- **Date:** 2026-12-24
- **Deciders:** NCode Group

## Context

Every package of this repository targets `net10.0`. The packages depend on Microsoft.Extensions abstractions, for
dependency injection, hosting, logging, options bound from configuration and health checks, and on
`System.Threading.RateLimiting`. Microsoft ships these packages in bands that follow the .NET major: the 10.0 band is
the one the `net10.0` shared framework carries, and the 11.0 band is built for .NET 11, though its packages still
target `net10.0` too. A package of the 11.0 band in a `net10.0` application runs app-local, beside the shared
framework's 10.0 copy of the same assembly.

A host on the `net10.0` shared framework that keeps every Microsoft.Extensions, ASP.NET Core and EF Core package on
its target framework's band refuses such a dependency, so it can reference no release whose packages depend on the
11.0 band ([#197](https://github.com/NCodeGroup/Coordination/issues/197)).

The 10.0 band's newest patch is 10.0.16, published 2026-12-08 with 11.0.1, for the Microsoft.Extensions runtime
packages, `System.Threading.RateLimiting` and `System.Text.Json` alike. `Microsoft.Extensions.Diagnostics.Testing`
and `Microsoft.Extensions.TimeProvider.Testing` come from the dotnet/extensions repository, whose versions carry the
.NET major and a monthly minor: 10.11.1, published 2026-11-20, is their newest of major 10, and it depends on the
10.0 band. GHSA-jhxf-6qff-p2jg (CVE-2026-128145) affects `System.Text.Json` 10.0.0 to 10.0.15 and 11.0.0. The
providers' clients ask for the band or below it: Npgsql 10.0.4 for Microsoft.Extensions.Logging.Abstractions 10.0.0 ([ADR-1031](1031-the-postgresql-provider-speaks-through-npgsql-and-can-share-the-hosts-data-source.md) keeps the provider on Npgsql's LTS line),
StackExchange.Redis 3.6.0 for 10.0.16, and Testcontainers 4.17.0, which only the tests reference, for 8.0.3
(nuget.org and the GitHub advisory database, read 2026-12-24).

A project that references the `Microsoft.AspNetCore.App` shared framework takes
Microsoft.Extensions.DependencyInjection, Diagnostics and Hosting from it. At the 10.0 band, NuGet prunes a
PackageReference to one of them and warns NU1510, an error under warnings as errors (a build of the repository,
2026-12-24).

## Decision

**A project that targets .NET compiles only against the Microsoft.Extensions packages, `System.Threading.RateLimiting`
and `System.Text.Json` of its target framework's major, so each released package depends on the band its target runs
on; a build target fails a project that compiles against another major.**

1. **The band.** For `net10.0`, the band is 10.0.x for the runtime packages and 10.y.z for the dotnet/extensions
   packages, such as `Microsoft.Extensions.Diagnostics.Testing`. Each package of the band that a project compiles
   against, directly or through another package, is of the target framework's major.
2. **One patch, pinned centrally.** `Directory.Packages.props` pins every package of the band at one patch, the newest
   past the dependency cooldown ([ADR-0009](project-template/0009-new-dependency-versions-wait-a-cooldown.md)): 10.0.16
   for the runtime packages and 10.11.1 for the dotnet/extensions packages. Transitive pinning stays on, so a
   dependency that asks for an earlier version of the band, such as Npgsql or Testcontainers, gets the pinned one,
   and `System.Text.Json` keeps its pin at the patched 10.0.16.
3. **The build enforces it.** `Directory.Build.props` holds the target `CoordinationBandPackages`, which runs once the
   references resolve in every project that targets .NET and fails the build with `NCC1066`, naming each package of
   another major the project compiles against. It reads the major from the target framework, so a project that moves
   to another target framework moves its band with it. `build/Test-BandCheck.ps1`, which CI runs, builds the fixtures in
   `tests/BandFixtures` to prove it: a direct reference and a transitive one of another major fail with `NCC1066`, and
   a reference on the band builds.
4. **Updates stay in the band.** Dependabot ignores a new major of `Microsoft.Extensions.*`,
   `System.Threading.RateLimiting` and `System.Text.Json` and offers each patch or minor of the band, as it ignores a
   new major of the .NET SDK. A new major of these packages arrives with the target framework that matches it, in a
   planned migration.
5. **Shared-framework packages.** A project that references a shared framework that carries a package of the band,
   such as `Microsoft.AspNetCore.App`, takes that package from the framework and has no PackageReference to it.

## Options considered

- **The band of the target framework's major, enforced by the build (chosen).** Every host on `net10.0` can take the
  packages, whatever it requires of its bands, and the packages run on the assemblies the shared framework already
  loads. A fix that lands only in a later band reaches the packages with the target framework that matches it.
- **The newest band, 11.0, on `net10.0`.** The packages get each fix and API of the newest band first, but a host that
  keeps its packages on its target framework's band can't reference them, and the 11.0 assemblies run app-local
  beside the shared framework's. Rejected: it shuts out the hosts the packages are built for.
- **A version range, such as `[10.0.0, 12.0.0)`.** Leaves the band to the host, but NuGet resolves a range to its lowest
  version, so a host restores 10.0.0, unpatched, wherever nothing else lifts it, and the tests cover a version no host
  runs. Rejected.
- **Targeting `net10.0` and `net11.0`, with a band each.** Serves both shared frameworks, but moves the repository to
  another target framework and doubles each build and test run. Left to a planned migration.
- **Review and Dependabot alone.** Needs no build code, but a new version of a dependency, such as a provider's
  client, can bring a package of another major with no line of this repository changing. Rejected: the build is the
  one check that sees the resolved packages.

## Consequences

- A host on `net10.0` references the packages with every Microsoft.Extensions package on its band, and each release's
  nuspecs list only 10.0.x versions of the band's packages.
- An API that only a later band has is out of reach until the packages target the framework that matches it.
- A security fix of the band arrives as a 10.0 patch, which Dependabot offers as any patch.
- A new dependency that brings a package of another major fails the build with `NCC1066`; it is pinned to the band in
  `Directory.Packages.props`, or not taken.
- A test project that references `Microsoft.AspNetCore.App` has no PackageReference to
  Microsoft.Extensions.DependencyInjection, Diagnostics or Hosting.
- You chose wrong if the hosts the packages serve take a later band on `net10.0` anyway, or if the 10.0 band stops
  getting patches while the packages still target `net10.0`.

## References

- [#197](https://github.com/NCodeGroup/Coordination/issues/197)
- `Directory.Packages.props`, `Directory.Build.props` and `.github/dependabot.yml`
- [ADR-1031](1031-the-postgresql-provider-speaks-through-npgsql-and-can-share-the-hosts-data-source.md), whose Npgsql
  line keeps the PostgreSQL provider on the band
- [GHSA-jhxf-6qff-p2jg](https://github.com/advisories/GHSA-jhxf-6qff-p2jg)
- [NU1510](https://learn.microsoft.com/nuget/reference/errors-and-warnings/nu1510)
