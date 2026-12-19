// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;

namespace NCode.Coordination.Etcd.Tests;

public sealed class EtcdProviderTests(EtcdServers servers)
{
    private const string KeyPrefix = "ncode-coordination/";

    private static EtcdProvider CreateProvider(
        ImmutableArray<Uri> endpoints,
        EtcdTransport? transport = null
    ) =>
        new(
            transport ?? EtcdTransport.Create(),
            EtcdProfiles.Cluster,
            new EtcdSettings(endpoints, KeyPrefix),
            null,
            TimeProvider.System
        );

    #region Declaration Tests

    [Fact]
    public void Declaration_Always_NamesTheProviderAndTheProfile()
    {
        using var provider = CreateProvider([new Uri("http://127.0.0.1:1/")]);

        Assert.Equal("etcd", provider.Declaration.Provider);
        Assert.Equal(EtcdProfiles.Cluster.Name, provider.Declaration.Profile);
    }

    [Fact]
    public void Declaration_Always_DeclaresEveryPrimitiveUnsupported()
    {
        using var provider = CreateProvider([new Uri("http://127.0.0.1:1/")]);

        var primitives = provider.Declaration.Primitives;

        Assert.Equal(14, primitives.Length);
        Assert.Equal(14, primitives.Select(support => support.Primitive).Distinct().Count());
        Assert.All(primitives, support =>
        {
            Assert.False(support.IsSupported);
            Assert.Equal(EtcdProvider.NotBuiltReason, support.UnsupportedReason);
        });
    }

    #endregion

    #region GetPrimitiveService Tests

    [Fact]
    public void GetPrimitiveService_ForAServiceType_IsNull()
    {
        using var provider = CreateProvider([new Uri("http://127.0.0.1:1/")]);

        var service = provider.GetPrimitiveService(typeof(IRecordService));

        Assert.Null(service);
    }

    [Fact]
    public void GetPrimitiveService_NullServiceType_Throws()
    {
        using var provider = CreateProvider([new Uri("http://127.0.0.1:1/")]);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            provider.GetPrimitiveService(null!)
        );

        Assert.Equal("serviceType", exception.ParamName);
    }

    #endregion

    #region ProbeAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task ProbeAsync_OnTheCluster_Passes(string release)
    {
        using var provider = CreateProvider(servers.Cluster(release).Endpoints);

        await provider.ProbeAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ProbeAsync_OnAClosedPort_IsUnavailable()
    {
        using var provider = CreateProvider([new Uri("http://127.0.0.1:1/")]);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            provider.ProbeAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
    }

    #endregion

    #region Dispose Tests

    [Fact]
    public void Dispose_OwnedClient_DisposesTheClient()
    {
        var transport = EtcdTransport.Create();
        var provider = CreateProvider([new Uri("http://127.0.0.1:1/")], transport);

        provider.Dispose();

        Assert.Throws<ObjectDisposedException>(() => transport.Client.CancelPendingRequests());
    }

    [Fact]
    public async Task DisposeAsync_HostClient_LeavesTheClientWorking()
    {
        using var client = new HttpClient();
        var transport = EtcdTransport.FromHostClient(client);
        var provider = CreateProvider([new Uri("http://127.0.0.1:1/")], transport);

        await provider.DisposeAsync();

        client.CancelPendingRequests();
    }

    #endregion
}
