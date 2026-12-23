// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Server;
using static NCode.Coordination.Consul.Tests.Servers.ConsulTestScope;

namespace NCode.Coordination.Consul.Tests.Servers;

public sealed class ConsulClusterTests : IDisposable
{
    private const int ServerCount = 3;

    private const int OnlyServer = 0;

    private static ReadOnlyMemory<byte> Value { get; } = "v"u8.ToArray();

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private ConsulServer CreateServer(Uri address)
    {
        var settings = new ConsulSettings(address, KeyPrefix);
        var transport = ConsulTransport.Create();
        Scope.Own(transport);

        return new ConsulServer(transport, settings);
    }

    #region WaitForLeaderAsync Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task WaitForLeaderAsync_WhenTheLeaderIsPaused_ReturnsAnotherServer(string release)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var image = ConsulImages.Of(release);
        await using var cluster = await ConsulCluster.StartAsync(
            image,
            ServerCount,
            cancellationToken
        );
        var leader = await cluster.WaitForLeaderAsync(ConsulCluster.NoServer, cancellationToken);

        await cluster.PauseAsync(leader, cancellationToken);
        var next = await ConsulFaultSupport.RunThenRepairAsync(
            token => cluster.WaitForLeaderAsync(leader, token),
            token => cluster.UnpauseAsync(leader, token),
            cancellationToken
        );

        Assert.NotEqual(leader, next);
        Assert.InRange(next, 0, ServerCount - 1);
    }

    #endregion

    #region StartAgainAsync Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task StartAgainAsync_AfterAStopOnDisk_KeepsTheServersData(string release)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var image = ConsulImages.Of(release);
        await using var cluster = await ConsulCluster.StartOnDiskAsync(image, 1, cancellationToken);
        var key = NewKey("restart");
        var before = CreateServer(cluster.Address);
        _ = await before.PutAsync(key, Value, cancellationToken);

        await cluster.StopAsync(OnlyServer, cancellationToken);
        await cluster.StartAgainAsync(OnlyServer, cancellationToken);
        var after = CreateServer(cluster.Address);
        var read = new ConsulRead { Consistent = true };
        var found = await after.ReadAsync(key, read, cancellationToken);

        var entry = Assert.Single(found.Entries);
        Assert.Equal(key, entry.Key);
    }

    #endregion
}
