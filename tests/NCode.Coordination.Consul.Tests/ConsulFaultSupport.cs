// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tests.Servers;

namespace NCode.Coordination.Consul.Tests;

/// <summary>
/// Helpers of the Consul provider's failover and restart tests that the etcd provider's tests don't share.
/// </summary>
internal static class ConsulFaultSupport
{
    /// <summary>
    /// Gets the index of the server that follows a leader, the one that a provider calls so that the leader's pause or
    /// stop is a failover that the follower forwards across.
    /// </summary>
    /// <param name="leader">The index of the leader.</param>
    /// <param name="serverCount">The number of servers of the cluster.</param>
    /// <returns>The index of the next server, or of the first server after the last.</returns>
    public static int FollowerOf(int leader, int serverCount) => (leader + 1) % serverCount;

    /// <summary>
    /// Creates a provider over a server's address, with no token and no sweep, and probes it as a host's start does,
    /// again while the probe fails as unavailable, as it does on a server that has just started and not yet registered
    /// its node, which a session needs.
    /// </summary>
    /// <param name="address">The address of the server that the provider calls.</param>
    /// <param name="profile">The profile of the provider.</param>
    /// <param name="cancellationToken">The token that cancels the creation.</param>
    /// <returns>The probed provider, which the caller disposes.</returns>
    public static ValueTask<ConsulProvider> CreateProviderAsync(
        Uri address,
        ConsulProfile profile,
        CancellationToken cancellationToken
    ) =>
        FaultSupport.WaitUntilAnsweredAsync(
            token => CreateProbedProviderAsync(address, profile, token),
            cancellationToken
        );

    /// <summary>
    /// Creates a provider over a server's address, with no token and no sweep, and probes it once.
    /// </summary>
    /// <param name="address">The address of the server that the provider calls.</param>
    /// <param name="profile">The profile of the provider.</param>
    /// <param name="cancellationToken">The token that cancels the creation.</param>
    /// <returns>The probed provider, which the caller disposes.</returns>
    private static async ValueTask<ConsulProvider> CreateProbedProviderAsync(
        Uri address,
        ConsulProfile profile,
        CancellationToken cancellationToken
    )
    {
        var settings = new ConsulSettings(address, ConsulTestScope.KeyPrefix)
        {
            SweepInterval = Timeout.InfiniteTimeSpan,
        };
        var transport = ConsulTransport.Create();
        var provider = new ConsulProvider(transport, profile, settings, ConsulHostServices.Default);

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
