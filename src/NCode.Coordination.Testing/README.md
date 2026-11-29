# NCode.Coordination.Testing

The conformance kit of [NCode.Coordination](https://github.com/NCodeGroup/Coordination): a contract suite per primitive
that a provider's xUnit tests derive from.

## Using it

Derive a sealed class from each suite the provider keeps and give it the provider under test, and, where the tests can,
a way to advance its clock and a way to drop its connections:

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

The repository's [README](https://github.com/NCodeGroup/Coordination#readme) has a quick start and the usage of each
part.
