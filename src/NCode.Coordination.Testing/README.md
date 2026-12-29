<!-- template:package-header -->
# NCode.Coordination.Testing

[![CI](https://github.com/NCodeGroup/Coordination/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/NCodeGroup/Coordination/actions/workflows/ci.yml?query=branch%3Amain) [![Target framework](https://img.shields.io/badge/dynamic/xml?url=https%3A%2F%2Fraw.githubusercontent.com%2FNCodeGroup%2FCoordination%2Fmain%2Fsrc%2FNCode.Coordination.Testing%2FNCode.Coordination.Testing.csproj&query=%2F%2FTargetFramework%20%7C%20%2F%2FTargetFrameworks&label=target&logo=dotnet&color=512BD4)](https://www.nuget.org/packages/NCode.Coordination.Testing#supportedframeworks-body-tab) [![License](https://img.shields.io/github/license/NCodeGroup/Coordination)](https://github.com/NCodeGroup/Coordination/blob/main/LICENSE.txt)
<!-- /template:package-header -->

The conformance kit of [NCode.Coordination](https://github.com/NCodeGroup/Coordination): a contract suite per primitive
that a provider's xUnit tests derive from.

```sh
dotnet add package NCode.Coordination.Testing
```

Reference it from a test project of a provider, whether one of the packages of NCode.Coordination or a provider of your
own, and the suites check the provider against the guarantees it declares.

## Using it

Derive a sealed class from each suite the provider keeps and give it the provider under test, and, where the tests can,
a way to advance its clock and a way to drop its connections. A server that ends sessions on a clock of its own, which
the target can't advance, names its `SessionTiming`: the shortest time to live it grants a session and the longest it
takes to end one, so the tests that let a session end wait in real time.

```csharp
public sealed class ValkeyLeaseContractTests : LeaseContractTests
{
    protected override ValueTask<ConformanceTarget> CreateTargetAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult(new ConformanceTarget(CreateProvider())
        {
            DropConnections = DropConnectionsAsync,
        });
}
```

Each suite covers its primitive's operations, edge cases and expiry, and skips what the provider declares unsupported.
Concurrent runs race three clients on each primitive while every call and return is recorded, and a checker searches
each key's history for a linearization against the primitive's sequential specification. Delivery checks hold
notifications and record watches to at most once with gap detection, and fault runs pause a lease holder and drop
connections. Each run checks only the guarantees the provider declares.

## Learn more

- [Guarantees](https://coordination.ncode.io/concepts/guarantees/): what a provider declares and the suites check.
- [Choose a provider](https://coordination.ncode.io/providers/choose-a-provider/): the providers the kit already verifies.
