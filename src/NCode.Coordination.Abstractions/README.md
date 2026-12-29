<!-- template:package-header -->
# NCode.Coordination.Abstractions

[![CI](https://github.com/NCodeGroup/Coordination/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/NCodeGroup/Coordination/actions/workflows/ci.yml?query=branch%3Amain) [![Target framework](https://img.shields.io/badge/dynamic/xml?url=https%3A%2F%2Fraw.githubusercontent.com%2FNCodeGroup%2FCoordination%2Fmain%2Fsrc%2FNCode.Coordination.Abstractions%2FNCode.Coordination.Abstractions.csproj&query=%2F%2FTargetFramework%20%7C%20%2F%2FTargetFrameworks&label=target&logo=dotnet&color=512BD4)](https://www.nuget.org/packages/NCode.Coordination.Abstractions#supportedframeworks-body-tab) [![License](https://img.shields.io/github/license/NCodeGroup/Coordination)](https://github.com/NCodeGroup/Coordination/blob/main/LICENSE.txt)
<!-- /template:package-header -->

The contracts of [NCode.Coordination](https://github.com/NCodeGroup/Coordination): an interface per primitive with its
operations, outcomes and failures, structured keys and keyspaces, the guarantee vocabulary, expiry, and the
declarations and requirements the composition checks.

```sh
dotnet add package NCode.Coordination.Abstractions
```

Most applications install `NCode.Coordination` instead, which brings this package with it. Reference this one alone to
write code that takes a primitive's interface without choosing a provider, or to write a provider.

## Using it

A provider implements these interfaces and declares the guarantees it keeps, and its configurator needs only this
package. A consumer resolves an interface, such as `ILeaseService`, from dependency injection once its host composes
coordination with NCode.Coordination:

```csharp
var leases = serviceProvider.GetRequiredService<ILeaseService>();
var resource = new Keyspace("orders").CreateKey("invoice-run");
var terms = LeaseTerms.ForTimeToLive(new TimeToLive(TimeSpan.FromSeconds(30)));
var result = await leases.TryAcquireAsync(resource, terms, null, cancellationToken);
```

An expected outcome, such as a resource another owner holds, is a result; a failure throws a `CoordinationException`
with a code and whether the operation may have taken effect.

## Learn more

- [Quick start](https://coordination.ncode.io/start/quick-start/): install the package, start a host and take a lease.
- [The primitives](https://coordination.ncode.io/start/primitives/): the fourteen building blocks, each with a guide and an example.
- [Guarantees](https://coordination.ncode.io/concepts/guarantees/): the vocabulary a provider declares and a host requires.
- [API reference](https://coordination.ncode.io/reference/api/): every public type and member.
