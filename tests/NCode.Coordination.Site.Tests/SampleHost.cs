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
        var services = new ServiceCollection();
        services.AddMetrics();
        services.AddSingleton(time);
        var binding = new ProviderBinding(InProcessCoordinationBuilderExtensions.ProviderName);
        services.AddCoordination(coordination => coordination.AddInProcessProvider().Bind(binding));
        return services.BuildServiceProvider();
    }
}
