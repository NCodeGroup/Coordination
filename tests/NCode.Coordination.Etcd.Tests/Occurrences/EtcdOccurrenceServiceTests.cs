// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Tests.Servers;

namespace NCode.Coordination.Etcd.Occurrences.Tests;

public sealed class EtcdOccurrenceServiceTests : IDisposable
{
    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static TimeSpan Minute { get; } = TimeSpan.FromMinutes(1);

    private static TimeToLive TimeToLive { get; } = new(Minute);

    private static EtcdKeys CreateKeys() => new(EtcdTestScope.KeyPrefix);

    private EtcdTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private EtcdOccurrenceService CreateService()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = CreateKeys();

        return new EtcdOccurrenceService(server, leases, keys);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullServer_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdOccurrenceService(null!, leases, keys)
        );

        Assert.Equal("server", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullLeases_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdOccurrenceService(server, null!, keys)
        );

        Assert.Equal("leases", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullKeys_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var leases = new EtcdLeases(server, TimeProvider.System);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdOccurrenceService(server, leases, null!)
        );

        Assert.Equal("keys", exception.ParamName);
    }

    #endregion

    #region TryRecordAsync Tests

    [Fact]
    public async Task TryRecordAsync_NullKey_Throws()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .TryRecordAsync(null!, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public async Task TryRecordAsync_NullTimeToLive_Throws()
    {
        var service = CreateService();
        var key = Keyspace.CreateKey("o");

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.TryRecordAsync(key, null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    #endregion
}
