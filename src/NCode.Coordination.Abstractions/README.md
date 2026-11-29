# NCode.Coordination.Abstractions

The contracts of [NCode.Coordination](https://github.com/NCodeGroup/Coordination): an interface per primitive with its
operations, outcomes and failures, structured keys and keyspaces, the guarantee vocabulary, expiry, and the
declarations and requirements the composition checks.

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

The repository's [README](https://github.com/NCodeGroup/Coordination#readme) has a quick start and the usage of each
part.
