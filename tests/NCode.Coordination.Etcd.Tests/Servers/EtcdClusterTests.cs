// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Wire;
using static NCode.Coordination.Etcd.Tests.Servers.EtcdTestScope;

namespace NCode.Coordination.Etcd.Tests.Servers;

public sealed class EtcdClusterTests : IDisposable
{
    private const int MemberCount = 3;

    private EtcdTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private EtcdServer CreateServer(ImmutableArray<Uri> endpoints)
    {
        var settings = new EtcdSettings(endpoints, KeyPrefix);
        var transport = EtcdTransport.Create();
        Scope.Own(transport);
        var server = new EtcdServer(transport, settings, null);
        Scope.Own(server);

        return server;
    }

    #region WaitForLeaderAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task WaitForLeaderAsync_WhenTheLeaderIsPaused_ReturnsAnotherMember(string release)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var image = EtcdImages.Of(release);
        await using var cluster = await EtcdCluster.StartAsync(
            image,
            MemberCount,
            cancellationToken
        );
        var leader = await cluster.WaitForLeaderAsync(EtcdCluster.NoMember, cancellationToken);

        await cluster.PauseAsync(leader, cancellationToken);
        int next;
        try
        {
            next = await cluster.WaitForLeaderAsync(leader, cancellationToken);
        }
        finally
        {
            await cluster.UnpauseAsync(leader, cancellationToken);
        }

        Assert.NotEqual(leader, next);
        Assert.InRange(next, 0, MemberCount - 1);
    }

    #endregion

    #region StartAgainAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task StartAgainAsync_AfterAStopOnDisk_KeepsTheMembersData(string release)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var image = EtcdImages.Of(release);
        await using var cluster = await EtcdCluster.StartOnDiskAsync(image, 1, cancellationToken);
        var key = NewKey("restart");
        var put = new EtcdPutRequest { Key = key, Value = [1] };
        var before = CreateServer(cluster.Endpoints);
        await before.PutAsync(put, cancellationToken);

        await cluster.StopAsync(0, cancellationToken);
        await cluster.StartAgainAsync(0, cancellationToken);
        var after = CreateServer(cluster.Endpoints);
        var range = new EtcdRangeRequest { Key = key };
        var response = await after.RangeAsync(range, cancellationToken);

        var stored = Assert.Single(response.Kvs);
        Assert.Equal(key, stored.Key);
    }

    #endregion
}
