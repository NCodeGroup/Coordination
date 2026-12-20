// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Tests.Servers;

namespace NCode.Coordination.Etcd.Occurrences.Tests;

public sealed class EtcdOccurrenceServiceTests : IDisposable
{
    private EtcdTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private static EtcdKeys CreateKeys() => new(EtcdTestScope.KeyPrefix);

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
}
