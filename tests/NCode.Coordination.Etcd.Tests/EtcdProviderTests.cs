// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;
using static NCode.Coordination.Etcd.Tests.Servers.EtcdTestScope;

namespace NCode.Coordination.Etcd.Tests;

public sealed class EtcdProviderTests(EtcdServers servers)
{
    private static EtcdProvider CreateProvider(
        ImmutableArray<Uri> endpoints,
        EtcdTransport? transport = null
    )
    {
        var effectiveTransport = transport ?? EtcdTransport.Create();
        var settings = new EtcdSettings(endpoints, KeyPrefix);

        return new EtcdProvider(
            effectiveTransport,
            EtcdProfiles.Cluster,
            settings,
            null,
            TimeProvider.System
        );
    }

    #region Declaration Property Tests

    [Fact]
    public void Declaration_Always_NamesTheProviderAndTheProfile()
    {
        var closedEndpoint = new Uri("http://127.0.0.1:1/");
        using var provider = CreateProvider([closedEndpoint]);

        Assert.Equal("etcd", provider.Declaration.Provider);
        Assert.Equal(EtcdProfiles.Cluster.Name, provider.Declaration.Profile);
    }

    [Fact]
    public void Declaration_Always_DeclaresEveryPrimitiveUnsupported()
    {
        var closedEndpoint = new Uri("http://127.0.0.1:1/");
        using var provider = CreateProvider([closedEndpoint]);

        var primitives = provider.Declaration.Primitives;
        var distinctPrimitives = primitives.Select(support => support.Primitive).Distinct().Count();

        Assert.Equal(14, primitives.Length);
        Assert.Equal(14, distinctPrimitives);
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
        var closedEndpoint = new Uri("http://127.0.0.1:1/");
        using var provider = CreateProvider([closedEndpoint]);

        var service = provider.GetPrimitiveService(typeof(IRecordService));

        Assert.Null(service);
    }

    [Fact]
    public void GetPrimitiveService_NullServiceType_Throws()
    {
        var closedEndpoint = new Uri("http://127.0.0.1:1/");
        using var provider = CreateProvider([closedEndpoint]);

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
        var cluster = servers.Cluster(release);
        using var provider = CreateProvider(cluster.Endpoints);

        var exception = await Record.ExceptionAsync(() =>
            provider.ProbeAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Null(exception);
    }

    [Fact]
    public async Task ProbeAsync_WhenTheConnectionIsRefused_IsUnavailable()
    {
        var handler = new RefusingHandler();
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var transport = EtcdTransport.FromHostClient(client);
        var endpoint = new Uri("http://127.0.0.1:2379/");
        using var provider = CreateProvider([endpoint], transport);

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
        var closedEndpoint = new Uri("http://127.0.0.1:1/");
        var provider = CreateProvider([closedEndpoint], transport);

        provider.Dispose();

        Assert.Throws<ObjectDisposedException>(() => transport.Client.CancelPendingRequests());
    }

    #endregion

    #region DisposeAsync Tests

    [Fact]
    public async Task DisposeAsync_HostClient_LeavesTheClientWorking()
    {
        using var client = new HttpClient();
        var transport = EtcdTransport.FromHostClient(client);
        var closedEndpoint = new Uri("http://127.0.0.1:1/");
        var provider = CreateProvider([closedEndpoint], transport);

        await provider.DisposeAsync();

        var exception = Record.Exception(client.CancelPendingRequests);
        Assert.Null(exception);
    }

    #endregion

    private sealed class RefusingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            var refused = new HttpRequestException(HttpRequestError.ConnectionError, "refused");
            return Task.FromException<HttpResponseMessage>(refused);
        }
    }
}
