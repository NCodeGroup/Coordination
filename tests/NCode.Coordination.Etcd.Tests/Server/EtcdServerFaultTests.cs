// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Text;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdServerFaultTests
{
    private const string KeyPrefix = "ncode-coordination/";

    private static byte[] NewKey()
    {
        var id = Guid.NewGuid().ToString("N");

        return Encoding.UTF8.GetBytes($"{KeyPrefix}test/{id}/");
    }

    private static EtcdServer CreateServer(
        EtcdTransport transport,
        ImmutableArray<Uri> endpoints,
        TimeSpan requestTimeout
    )
    {
        var settings = new EtcdSettings(endpoints, KeyPrefix) { RequestTimeout = requestTimeout };

        return new EtcdServer(transport, settings, null);
    }

    #region PutAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task PutAsync_WithPausedFollowers_IsUnknownWhileRangeAsyncIsKnown(string release)
    {
        var image = EtcdImages.Of(release);
        await using var cluster = await EtcdCluster.StartAsync(
            image,
            3,
            authentication: false,
            TestContext.Current.CancellationToken
        );
        using var transport = EtcdTransport.Create();
        var timeout = TimeSpan.FromSeconds(20);
        using var server = CreateServer(transport, [cluster.Endpoints[0]], timeout);
        var key = NewKey();
        var put = new EtcdPutRequest { Key = key, Value = [1] };
        var range = new EtcdRangeRequest { Key = key, RangeEnd = EtcdKeys.RangeEnd(key) };
        var response = await server.PutAsync(put, TestContext.Current.CancellationToken);
        await cluster.PauseAsync(1, TestContext.Current.CancellationToken);
        await cluster.PauseAsync(2, TestContext.Current.CancellationToken);

        var writeException = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(put, TestContext.Current.CancellationToken).AsTask()
        );
        var readException = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(range, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.NotNull(response.Header);
        Assert.Equal(CoordinationErrorCodes.Unavailable, writeException.Code);
        Assert.True(writeException.OutcomeUnknown);
        Assert.Equal(CoordinationErrorCodes.Unavailable, readException.Code);
        Assert.False(readException.OutcomeUnknown);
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
            authentication: false,
            TestContext.Current.CancellationToken
        );
        using var transport = EtcdTransport.Create();
        var timeout = TimeSpan.FromSeconds(2);
        using var server = CreateServer(transport, [cluster.Endpoints[0]], timeout);
        var put = new EtcdPutRequest { Key = NewKey(), Value = [1] };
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
}
