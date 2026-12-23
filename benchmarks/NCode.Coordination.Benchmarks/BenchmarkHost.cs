// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace NCode.Coordination.Benchmarks;

/// <summary>
/// Builds the hosts that a run's workloads go through, each with a provider of its own against one server.
/// </summary>
internal static class BenchmarkHost
{
    /// <summary>
    /// Builds a host that holds the server's provider, and the server itself for a workload that builds more hosts.
    /// </summary>
    /// <param name="server">The server that the host's provider is registered against.</param>
    /// <returns>The host, which is not started.</returns>
    public static IHost Create(BenchmarkServer server)
    {
        var settings = new HostApplicationBuilderSettings();
        var builder = Host.CreateEmptyApplicationBuilder(settings);
        builder.Services.AddSingleton(server);
        builder.Services.AddCoordination(server.Configure);

        return builder.Build();
    }
}
