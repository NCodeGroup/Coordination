// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;
using static NCode.Coordination.Etcd.Tests.Servers.EtcdTestScope;

namespace NCode.Coordination.Etcd.Tests;

public sealed class EtcdProviderTests(EtcdServers servers)
{
    private static Uri ClosedEndpoint { get; } = new("http://127.0.0.1:1/");

    public static TheoryData<EtcdProfile> Profiles =>
        [EtcdProfiles.Cluster, EtcdProfiles.SingleMember];

    public static TheoryData<Type> ServedServiceTypes =>
        [
            typeof(IOccurrenceService),
            typeof(ISetService),
            typeof(ICounterService),
            typeof(ISequenceService),
        ];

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
        using var provider = CreateProvider([ClosedEndpoint]);

        Assert.Equal("etcd", provider.Declaration.Provider);
        Assert.Equal(EtcdProfiles.Cluster.Name, provider.Declaration.Profile);
    }

    [Fact]
    public void Declaration_Always_DeclaresEveryPrimitiveTheProviderDoesNotServeUnsupported()
    {
        using var provider = CreateProvider([ClosedEndpoint]);

        var primitives = provider.Declaration.Primitives;
        var declared = primitives.Select(support => support.Primitive);

        Assert.Equal<Primitive>(Primitives.All, declared);
        Primitive[] served =
        [
            Primitives.Occurrence,
            Primitives.Set,
            Primitives.Counter,
            Primitives.Sequence,
        ];
        var unserved = primitives.Where(support => !served.Contains(support.Primitive));
        Assert.All(unserved, support =>
        {
            Assert.False(support.IsSupported);
            Assert.Equal(EtcdProvider.NotBuiltReason, support.UnsupportedReason);
        });
    }

    #endregion

    #region Declare Tests

    [Fact]
    public void Declare_NullProfile_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => EtcdProvider.Declare(null!));

        Assert.Equal("profile", exception.ParamName);
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void Declare_Profile_DeclaresTheServedPrimitivesWithItsConsistency(EtcdProfile profile)
    {
        var primitives = EtcdProvider.Declare(profile);

        var consistency = profile.Consistency;
        Guarantee[] expiring = [consistency, Guarantees.Durable, Guarantees.ServerClock];
        Guarantee[] counting =
        [
            consistency,
            Guarantees.Durable,
            Guarantees.ServerClock,
            Guarantees.AtomicAcrossPartitions,
        ];
        Guarantee[] sequencing = [consistency, Guarantees.Durable];

        PrimitiveSupport Support(Primitive primitive) =>
            primitives.Single(support => support.Primitive == primitive);

        var occurrence = Support(Primitives.Occurrence);
        var set = Support(Primitives.Set);
        var counter = Support(Primitives.Counter);
        var sequence = Support(Primitives.Sequence);

        Assert.Equal<Guarantee>(expiring, occurrence.Guarantees);
        Assert.Equal<Guarantee>(expiring, set.Guarantees);
        Assert.Equal<Guarantee>(counting, counter.Guarantees);
        Assert.Equal<Guarantee>(sequencing, sequence.Guarantees);
    }

    #endregion

    #region GetPrimitiveService Tests

    [Fact]
    public void GetPrimitiveService_ForAServiceType_IsNull()
    {
        using var provider = CreateProvider([ClosedEndpoint]);

        var service = provider.GetPrimitiveService(typeof(IRecordService));

        Assert.Null(service);
    }

    [Theory]
    [MemberData(nameof(ServedServiceTypes))]
    public void GetPrimitiveService_ForAServedPrimitive_ImplementsItsService(Type serviceType)
    {
        using var provider = CreateProvider([ClosedEndpoint]);

        var service = provider.GetPrimitiveService(serviceType);

        Assert.NotNull(service);
        Assert.IsAssignableFrom(serviceType, service);
    }

    [Fact]
    public void GetPrimitiveService_NullServiceType_Throws()
    {
        using var provider = CreateProvider([ClosedEndpoint]);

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
        var provider = CreateProvider([ClosedEndpoint], transport);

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
        var provider = CreateProvider([ClosedEndpoint], transport);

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
