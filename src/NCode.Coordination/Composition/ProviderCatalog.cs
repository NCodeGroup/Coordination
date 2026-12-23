// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Runtime.ExceptionServices;

namespace NCode.Coordination.Composition;

/// <summary>
/// The providers an application registered, created once and found by name.
/// </summary>
internal class ProviderCatalog
{
    /// <summary>
    /// Creates the providers from their factories, recording a failure for each one that cannot be accepted. A factory
    /// that throws stops the creation, and the providers created before it are kept.
    /// </summary>
    /// <param name="factories">The provider factories, in registration order.</param>
    /// <param name="services">The application's services, which each factory receives.</param>
    /// <returns>The catalog of the accepted providers and the failures found.</returns>
    public static Checked<ProviderCatalog> Create(
        IEnumerable<Func<IServiceProvider, ICoordinationProvider>> factories,
        IServiceProvider services
    )
    {
        ArgumentNullException.ThrowIfNull(factories);
        ArgumentNullException.ThrowIfNull(services);

        var failures = new List<string>();
        var providers = ImmutableArray.CreateBuilder<ICoordinationProvider>();
        var created = ImmutableArray.CreateBuilder<ICoordinationProvider>();
        var byName = new Dictionary<string, ICoordinationProvider>(StringComparer.Ordinal);
        ExceptionDispatchInfo? factoryFailure = null;
        foreach (var factory in factories)
        {
            ICoordinationProvider provider;
            try
            {
                provider = factory(services);
            }
            catch (Exception exception)
            {
                factoryFailure = ExceptionDispatchInfo.Capture(exception);
                break;
            }

            if (provider is null)
            {
                failures.Add("A provider factory returned no provider.");
                continue;
            }

            created.Add(provider);

            ProviderDeclaration declaration;
            try
            {
                declaration = provider.Declaration;
            }
            catch (Exception exception)
            {
                factoryFailure = ExceptionDispatchInfo.Capture(exception);
                break;
            }

            var name = declaration.Provider;
            if (!byName.TryAdd(name, provider))
            {
                failures.Add($"Two providers are named '{name}'.");
                continue;
            }

            providers.Add(provider);

            var listed = new HashSet<Primitive>();
            foreach (var support in declaration.Primitives)
            {
                if (!listed.Add(support.Primitive))
                {
                    failures.Add(
                        $"The provider '{name}' lists the primitive '{support.Primitive.Name}' more than once."
                    );
                }
            }
        }

        var accepted = providers.ToImmutable();
        var createdProviders = created.ToImmutable();
        var frozenByName = byName.ToFrozenDictionary();
        var catalog = new ProviderCatalog(accepted, createdProviders, frozenByName, factoryFailure);
        return new Checked<ProviderCatalog>(catalog, [.. failures]);
    }

    /// <summary>
    /// Creates a catalog over the accepted providers.
    /// </summary>
    /// <param name="providers">The accepted providers, in registration order.</param>
    /// <param name="created">Every provider a factory returned, accepted or not, in creation order.</param>
    /// <param name="byName">The accepted providers by name.</param>
    /// <param name="factoryFailure">
    /// The exception a provider factory or a provider's declaration threw, or null.
    /// </param>
    private ProviderCatalog(
        ImmutableArray<ICoordinationProvider> providers,
        ImmutableArray<ICoordinationProvider> created,
        FrozenDictionary<string, ICoordinationProvider> byName,
        ExceptionDispatchInfo? factoryFailure
    )
    {
        Providers = providers;
        Created = created;
        ByName = byName;
        FactoryFailure = factoryFailure;
    }

    /// <summary>
    /// Gets the accepted providers, in registration order.
    /// </summary>
    public ImmutableArray<ICoordinationProvider> Providers { get; }

    /// <summary>
    /// Gets every provider a factory returned, accepted or not, in creation order.
    /// </summary>
    public ImmutableArray<ICoordinationProvider> Created { get; }

    /// <summary>
    /// Gets the exception a provider factory or a provider's declaration threw, or null when none did.
    /// </summary>
    public ExceptionDispatchInfo? FactoryFailure { get; }

    /// <summary>
    /// Gets the accepted providers by the name their declarations give.
    /// </summary>
    private FrozenDictionary<string, ICoordinationProvider> ByName { get; }

    /// <summary>
    /// Finds a provider by the name its declaration gives.
    /// </summary>
    /// <param name="name">The provider's name.</param>
    /// <returns>The provider, or null when none has the name.</returns>
    public ICoordinationProvider? Find(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return ByName.GetValueOrDefault(name);
    }
}
