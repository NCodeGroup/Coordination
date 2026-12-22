// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Diagnostics;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;

namespace NCode.Coordination.Etcd.Tests;

/// <summary>
/// Helpers that the etcd provider's failover and restart tests share.
/// </summary>
internal static class EtcdFaultSupport
{
    /// <summary>
    /// Gets how long a test waits for a member to answer again.
    /// </summary>
    private static TimeSpan WaitLimit { get; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets how long a test pauses between two tries of a call that failed as unavailable.
    /// </summary>
    private static TimeSpan RetryPause { get; } = TimeSpan.FromMilliseconds(200);

    // ADR-1055 F6 gives how long an election takes and how long a member whose leader is paused waits before it fails
    // a write.
    /// <summary>
    /// Gets how long a request of a fault test waits for its answer, 3 seconds: longer than an election, and shorter
    /// than a member whose leader is paused waits before it fails a write, so the request moves to the next member
    /// sooner.
    /// </summary>
    public static TimeSpan FaultRequestTimeout { get; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Creates a keyspace with a unique id, so that no other test sees its keys.
    /// </summary>
    /// <returns>The keyspace.</returns>
    public static Keyspace CreateKeyspace()
    {
        var id = Guid.NewGuid();
        return new Keyspace("fault", id);
    }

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

    /// <summary>
    /// Gets a primitive service of the provider, failing the test when the provider offers none.
    /// </summary>
    /// <typeparam name="TService">The service interface to get.</typeparam>
    /// <param name="provider">The provider that offers the service.</param>
    /// <returns>The service.</returns>
    public static TService GetService<TService>(ICoordinationProvider provider)
        where TService : class
    {
        var service = provider.GetPrimitiveService(typeof(TService)) as TService;
        Assert.NotNull(service);

        return service;
    }

    /// <summary>
    /// Repeats a call until it stops failing as unavailable, which is how a client sees a cluster that is electing a
    /// leader or a member that is starting, and fails the test when a failure isn't unavailable or the call fails for
    /// too long.
    /// </summary>
    /// <typeparam name="T">The type of the call's result.</typeparam>
    /// <param name="call">The call to repeat.</param>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>The result of the call that succeeded.</returns>
    public static async ValueTask<T> WaitUntilAnsweredAsync<T>(
        Func<CancellationToken, ValueTask<T>> call,
        CancellationToken cancellationToken
    )
    {
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return await call(cancellationToken);
            }
            catch (CoordinationException exception)
            {
                Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
                Assert.True(
                    elapsed.Elapsed < WaitLimit,
                    $"The cluster did not answer within {WaitLimit}: {exception.Message}"
                );
                await Task.Delay(RetryPause, cancellationToken);
            }
        }
    }
}
