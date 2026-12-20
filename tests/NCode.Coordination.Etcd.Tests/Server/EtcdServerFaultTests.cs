// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Wire;
using static NCode.Coordination.Etcd.Tests.Servers.EtcdTestScope;

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdServerFaultTests
{
    private static TimeSpan FollowerTimeout { get; } = TimeSpan.FromSeconds(20);

    private static EtcdServer CreateServer(
        EtcdTransport transport,
        ImmutableArray<Uri> endpoints,
        TimeSpan requestTimeout
    )
    {
        var settings = new EtcdSettings(endpoints, KeyPrefix) { RequestTimeout = requestTimeout };

        return new EtcdServer(transport, settings, null);
    }

    private static async ValueTask<byte[]> WriteAndPauseFollowersAsync(
        EtcdCluster cluster,
        EtcdServer server,
        CancellationToken cancellationToken
    )
    {
        var key = NewKey("test");
        var put = new EtcdPutRequest { Key = key, Value = [1] };
        var response = await server.PutAsync(put, cancellationToken);
        Assert.NotNull(response.Header);
        await cluster.PauseAsync(1, cancellationToken);
        await cluster.PauseAsync(2, cancellationToken);

        return key;
    }

    #region PutAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task PutAsync_WithPausedFollowers_IsUnavailableAndUnknown(string release)
    {
        var image = EtcdImages.Of(release);
        await using var cluster = await EtcdCluster.StartAsync(
            image,
            3,
            TestContext.Current.CancellationToken
        );
        using var transport = EtcdTransport.Create();
        using var server = CreateServer(transport, [cluster.Endpoints[0]], FollowerTimeout);
        var key = await WriteAndPauseFollowersAsync(
            cluster,
            server,
            TestContext.Current.CancellationToken
        );
        var put = new EtcdPutRequest { Key = key, Value = [2] };

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(put, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task PutAsync_OnAPausedMember_TimesOutUnknown(string release)
    {
        var image = EtcdImages.Of(release);
        await using var cluster = await EtcdCluster.StartAsync(
            image,
            1,
            TestContext.Current.CancellationToken
        );
        using var transport = EtcdTransport.Create();
        var timeout = TimeSpan.FromSeconds(2);
        using var server = CreateServer(transport, [cluster.Endpoints[0]], timeout);
        var put = new EtcdPutRequest { Key = NewKey("test"), Value = [1] };
        var response = await server.PutAsync(put, TestContext.Current.CancellationToken);
        await cluster.PauseAsync(0, TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(put, TestContext.Current.CancellationToken).AsTask()
        );
        await cluster.UnpauseAsync(0, TestContext.Current.CancellationToken);

        Assert.NotNull(response.Header);
        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
        Assert.IsAssignableFrom<OperationCanceledException>(exception.InnerException);
    }

    #endregion

    #region RangeAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task RangeAsync_WithPausedFollowers_IsUnavailableAndKnown(string release)
    {
        var image = EtcdImages.Of(release);
        await using var cluster = await EtcdCluster.StartAsync(
            image,
            3,
            TestContext.Current.CancellationToken
        );
        using var transport = EtcdTransport.Create();
        using var server = CreateServer(transport, [cluster.Endpoints[0]], FollowerTimeout);
        var key = await WriteAndPauseFollowersAsync(
            cluster,
            server,
            TestContext.Current.CancellationToken
        );
        var rangeEnd = EtcdKeys.RangeEnd(key);
        var range = new EtcdRangeRequest { Key = key, RangeEnd = rangeEnd };

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(range, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    #endregion
}
