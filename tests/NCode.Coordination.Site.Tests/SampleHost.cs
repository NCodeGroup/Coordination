// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;

namespace NCode.Coordination.Site.Tests;

/// <summary>
/// Builds the coordination services the documentation site's samples run on.
/// </summary>
internal static class SampleHost
{
    /// <summary>
    /// Builds them over the in-process provider, which expires on <paramref name="time"/>.
    /// </summary>
    public static ServiceProvider Create(TimeProvider time)
    {
        var serviceCollection = new ServiceCollection();
        serviceCollection.AddMetrics();
        serviceCollection.AddSingleton(time);
        var binding = new ProviderBinding(InProcessCoordinationBuilderExtensions.ProviderName);
        serviceCollection.AddCoordination(coordination =>
            coordination.AddInProcessProvider().Bind(binding)
        );
        return serviceCollection.BuildServiceProvider();
    }
}
