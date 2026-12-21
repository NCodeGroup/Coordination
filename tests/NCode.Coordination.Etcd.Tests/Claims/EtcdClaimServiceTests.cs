// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Tests.Servers;

namespace NCode.Coordination.Etcd.Claims.Tests;

public sealed class EtcdClaimServiceTests : IDisposable
{
    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static TimeSpan Minute { get; } = TimeSpan.FromMinutes(1);

    private static TimeToLive TimeToLive { get; } = new(Minute);

    private static DateTimeOffset Start { get; } = new(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);

    private static TimeWindow Window { get; } = new(Start, Minute);

    private static EtcdKeys CreateKeys() => new(EtcdTestScope.KeyPrefix);

    private EtcdTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private EtcdClaimService CreateService()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = CreateKeys();

        return new EtcdClaimService(server, leases, keys);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullServer_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdClaimService(null!, leases, keys)
        );

        Assert.Equal("server", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullLeases_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdClaimService(server, null!, keys)
        );

        Assert.Equal("leases", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullKeys_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var leases = new EtcdLeases(server, TimeProvider.System);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdClaimService(server, leases, null!)
        );

        Assert.Equal("keys", exception.ParamName);
    }

    #endregion

    #region TryClaimAsync Tests

    [Fact]
    public async Task TryClaimAsync_NullName_Throws()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .TryClaimAsync(
                    null!,
                    Window,
                    TimeToLive,
                    null,
                    TestContext.Current.CancellationToken
                )
                .AsTask()
        );

        Assert.Equal("name", exception.ParamName);
    }

    [Fact]
    public async Task TryClaimAsync_NullWindow_Throws()
    {
        var service = CreateService();
        var name = Keyspace.CreateKey("claim");

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .TryClaimAsync(name, null!, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("window", exception.ParamName);
    }

    [Fact]
    public async Task TryClaimAsync_NullTimeToLive_Throws()
    {
        var service = CreateService();
        var name = Keyspace.CreateKey("claim");

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .TryClaimAsync(name, Window, null!, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    #endregion
}
