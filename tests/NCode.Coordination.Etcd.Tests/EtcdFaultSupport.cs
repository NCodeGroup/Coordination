// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;

namespace NCode.Coordination.Etcd.Tests;

/// <summary>
/// Helpers of the etcd provider's failover and restart tests that the Consul provider's tests don't share.
/// </summary>
internal static class EtcdFaultSupport
{
    // ADR-1055 F6 gives how long an election takes and how long a member whose leader is paused waits before it fails
    // a write.
    /// <summary>
    /// Gets how long a request of a fault test waits for its answer: longer than an election, and shorter than a member
    /// whose leader is paused waits before it fails a write, so the request moves to the next member sooner.
    /// </summary>
    public static TimeSpan FaultRequestTimeout { get; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Returns the endpoints of a cluster's members with one member's first, so that the provider's first request goes
    /// to that member.
    /// </summary>
    /// <param name="cluster">The cluster.</param>
    /// <param name="first">The index of the member whose endpoint comes first.</param>
    /// <returns>The endpoints.</returns>
    public static ImmutableArray<Uri> EndpointsFrom(EtcdCluster cluster, int first)
    {
        var endpoints = cluster.Endpoints;
        var builder = ImmutableArray.CreateBuilder<Uri>(endpoints.Length);
        builder.Add(endpoints[first]);
        for (var index = 0; index < endpoints.Length; index++)
        {
            if (index != first)
            {
                builder.Add(endpoints[index]);
            }
        }

        return builder.MoveToImmutable();
    }

    /// <summary>
    /// Creates a provider over endpoints, as no user, and probes it as a host's start does.
    /// </summary>
    /// <param name="endpoints">The endpoints of the members.</param>
    /// <param name="profile">The profile of the provider.</param>
    /// <param name="requestTimeout">How long each request waits for its answer.</param>
    /// <param name="cancellationToken">The token that cancels the creation.</param>
    /// <returns>The probed provider, which the caller disposes.</returns>
    public static async ValueTask<EtcdProvider> CreateProviderAsync(
        ImmutableArray<Uri> endpoints,
        EtcdProfile profile,
        TimeSpan requestTimeout,
        CancellationToken cancellationToken
    )
    {
        var settings = new EtcdSettings(endpoints, EtcdTestScope.KeyPrefix)
        {
            RequestTimeout = requestTimeout,
        };
        var transport = EtcdTransport.Create();
        var provider = new EtcdProvider(
            transport,
            profile,
            settings,
            null,
            EtcdHostServices.Default
        );

        try
        {
            await provider.ProbeAsync(cancellationToken);
        }
        catch
        {
            provider.Dispose();
            throw;
        }

        return provider;
    }
}
