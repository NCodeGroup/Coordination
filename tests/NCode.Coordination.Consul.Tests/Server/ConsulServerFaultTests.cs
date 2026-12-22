// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Tests.Servers;
using static NCode.Coordination.Consul.Tests.Servers.ConsulTestScope;

namespace NCode.Coordination.Consul.Server.Tests;

public sealed class ConsulServerFaultTests
{
    private static TimeSpan QuorumTimeout { get; } = TimeSpan.FromSeconds(20);

    private static ConsulServer CreateServer(
        ConsulTransport transport,
        Uri address,
        TimeSpan requestTimeout
    )
    {
        var settings = new ConsulSettings(address, KeyPrefix) { RequestTimeout = requestTimeout };

        return new ConsulServer(transport, settings);
    }

    private static async ValueTask<string> WriteAndPauseFollowersAsync(
        ConsulCluster cluster,
        ConsulServer server,
        CancellationToken cancellationToken
    )
    {
        var key = NewKey("seam");
        byte[] value = [1];
        var put = await server.PutAsync(key, value, cancellationToken);
        Assert.True(put);
        await cluster.PauseAsync(1, cancellationToken);
        await cluster.PauseAsync(2, cancellationToken);

        return key;
    }

    #region PutAsync Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task PutAsync_WithPausedFollowers_IsUnavailableAndUnknown(string release)
    {
        var image = ConsulImages.Of(release);
        await using var cluster = await ConsulCluster.StartAsync(
            image,
            3,
            TestContext.Current.CancellationToken
        );
        using var transport = ConsulTransport.Create();
        var server = CreateServer(transport, cluster.Address, QuorumTimeout);
        var key = await WriteAndPauseFollowersAsync(
            cluster,
            server,
            TestContext.Current.CancellationToken
        );
        byte[] value = [2];

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(key, value, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task PutAsync_OnAPausedServer_TimesOutUnknown(string release)
    {
        var image = ConsulImages.Of(release);
        await using var cluster = await ConsulCluster.StartAsync(
            image,
            1,
            TestContext.Current.CancellationToken
        );
        using var transport = ConsulTransport.Create();
        var timeout = TimeSpan.FromSeconds(2);
        var server = CreateServer(transport, cluster.Address, timeout);
        var key = NewKey("seam");
        byte[] value = [1];
        var first = await server.PutAsync(key, value, TestContext.Current.CancellationToken);
        await cluster.PauseAsync(0, TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(key, value, TestContext.Current.CancellationToken).AsTask()
        );
        await cluster.UnpauseAsync(0, TestContext.Current.CancellationToken);

        Assert.True(first);
        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
        Assert.IsAssignableFrom<OperationCanceledException>(exception.InnerException);
    }

    #endregion

    #region ReadAsync Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task ReadAsync_ConsistentWithPausedFollowers_IsUnavailableAndKnown(string release)
    {
        var image = ConsulImages.Of(release);
        await using var cluster = await ConsulCluster.StartAsync(
            image,
            3,
            TestContext.Current.CancellationToken
        );
        using var transport = ConsulTransport.Create();
        var server = CreateServer(transport, cluster.Address, QuorumTimeout);
        var key = await WriteAndPauseFollowersAsync(
            cluster,
            server,
            TestContext.Current.CancellationToken
        );
        var read = new ConsulRead { Consistent = true };

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.ReadAsync(key, read, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    #endregion
}
