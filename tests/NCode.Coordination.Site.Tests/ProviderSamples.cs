// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace NCode.Coordination.Site.Tests;

// Holds the samples that the documentation site's provider pages show, so it mirrors no single type.
public sealed class ProviderSamples
{
    private const string OrdersCluster = "orders";

    private const string BillingCluster = "billing";

    private const string ProviderTag = "ncode.coordination.provider";

    #region AddInProcessProvider Tests

    [Fact]
    public async Task AddInProcessProvider_WhenBoundOnASingleNode_RoutesLeasesToIt()
    {
        // begin-snippet: InProcessProvider
        var builder = Host.CreateApplicationBuilder();
        var binding = new ProviderBinding(InProcessCoordinationBuilderExtensions.ProviderName);
        builder.Services.AddCoordination(coordination =>
            coordination.AddInProcessProvider().Bind(binding).UseSingleNode()
        );
        // end-snippet

        var provider = await GetLeaseProviderAsync(builder, OrdersCluster);

        Assert.Equal(InProcessCoordinationBuilderExtensions.ProviderName, provider);
    }

    #endregion

    #region AddRespProvider Tests

    [Fact]
    public async Task AddRespProvider_WhenBound_RoutesLeasesToIt()
    {
        // begin-snippet: RespProvider
        var builder = Host.CreateApplicationBuilder();
        var binding = new ProviderBinding(RespCoordinationBuilderExtensions.ProviderName);
        builder.Services.AddCoordination(coordination =>
            coordination
                .AddRespProvider(resp => resp.Configuration = "valkey.internal:6379,ssl=true")
                .Bind(binding)
        );
        // end-snippet

        var provider = await GetLeaseProviderAsync(builder, OrdersCluster);

        Assert.Equal(RespCoordinationBuilderExtensions.ProviderName, provider);
    }

    #endregion

    #region AddPostgreSqlProvider Tests

    [Fact]
    public async Task AddPostgreSqlProvider_WhenBound_RoutesLeasesToIt()
    {
        // begin-snippet: PostgreSqlProvider
        var builder = Host.CreateApplicationBuilder();
        const string connectionString =
            "Host=db.internal;Database=app;Username=app;SSL Mode=VerifyFull";
        var binding = new ProviderBinding(PostgreSqlCoordinationBuilderExtensions.ProviderName);
        builder.Services.AddCoordination(coordination =>
            coordination
                .AddPostgreSqlProvider(postgreSql => postgreSql.ConnectionString = connectionString)
                .Bind(binding)
        );
        // end-snippet

        var provider = await GetLeaseProviderAsync(builder, OrdersCluster);

        Assert.Equal(PostgreSqlCoordinationBuilderExtensions.ProviderName, provider);
    }

    #endregion

    #region AddEtcdProvider Tests

    [Fact]
    public async Task AddEtcdProvider_WhenBound_RoutesLeasesToIt()
    {
        // begin-snippet: EtcdProvider
        var builder = Host.CreateApplicationBuilder();
        var endpoint = new Uri("https://etcd-0.internal:2379");
        var binding = new ProviderBinding(EtcdCoordinationBuilderExtensions.ProviderName);
        builder.Services.AddCoordination(coordination =>
            coordination.AddEtcdProvider(etcd => etcd.Endpoints.Add(endpoint)).Bind(binding)
        );
        // end-snippet

        var provider = await GetLeaseProviderAsync(builder, OrdersCluster);

        Assert.Equal(EtcdCoordinationBuilderExtensions.ProviderName, provider);
    }

    #endregion

    #region AddConsulProvider Tests

    [Fact]
    public async Task AddConsulProvider_WhenBound_RoutesLeasesToIt()
    {
        // begin-snippet: ConsulProvider
        var builder = Host.CreateApplicationBuilder();
        var address = new Uri("https://consul.internal:8501");
        var binding = new ProviderBinding(ConsulCoordinationBuilderExtensions.ProviderName);
        builder.Services.AddCoordination(coordination =>
            coordination.AddConsulProvider(consul => consul.Address = address).Bind(binding)
        );
        // end-snippet

        var provider = await GetLeaseProviderAsync(builder, OrdersCluster);

        Assert.Equal(ConsulCoordinationBuilderExtensions.ProviderName, provider);
    }

    #endregion

    #region Bind Tests

    [Fact]
    public async Task Bind_WhenAKeyspaceHasItsOwnProvider_RoutesOnlyThatKeyspaceToIt()
    {
        // begin-snippet: MixProviders
        var builder = Host.CreateApplicationBuilder();
        var endpoint = new Uri("https://etcd-0.internal:2379");
        var everything = new ProviderBinding(RespCoordinationBuilderExtensions.ProviderName);
        var billing = new ProviderBinding(EtcdCoordinationBuilderExtensions.ProviderName)
        {
            Keyspace = new Keyspace("billing"),
        };
        builder.Services.AddCoordination(coordination =>
            coordination
                .AddRespProvider(resp => resp.Configuration = "valkey.internal:6379,ssl=true")
                .AddEtcdProvider(etcd => etcd.Endpoints.Add(endpoint))
                .Bind(everything)
                .Bind(billing)
        );
        // end-snippet

        var billingProvider = await GetLeaseProviderAsync(builder, BillingCluster);
        var ordersProvider = await GetLeaseProviderAsync(builder, OrdersCluster);

        Assert.Equal(EtcdCoordinationBuilderExtensions.ProviderName, billingProvider);
        Assert.Equal(RespCoordinationBuilderExtensions.ProviderName, ordersProvider);
    }

    #endregion

    // Reads the provider from the span of a lease call that is canceled before it reaches a server.
    private static async ValueTask<string?> GetLeaseProviderAsync(
        HostApplicationBuilder builder,
        string cluster
    )
    {
        using var caller = new Activity(nameof(GetLeaseProviderAsync));
        caller.Start();
        var traceId = caller.TraceId;
        string? provider = null;
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == CoordinationTelemetry.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                ActivitySamplingResult.AllData,
            ActivityStopped = activity =>
            {
                if (activity.TraceId == traceId)
                {
                    provider = activity.GetTagItem(ProviderTag) as string;
                }
            },
        };
        ActivitySource.AddActivityListener(listener);

        await using var services = builder.Services.BuildServiceProvider();
        var leases = services.GetRequiredService<ILeaseService>();
        var keyspace = new Keyspace(cluster);
        var resource = new CoordinationKey(keyspace, "nightly-report");
        var duration = TimeSpan.FromSeconds(30);
        var timeToLive = new TimeToLive(duration);
        var terms = LeaseTerms.ForTimeToLive(timeToLive);
        var canceled = new CancellationToken(canceled: true);
        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await leases.TryAcquireAsync(resource, terms, null, canceled)
        );
        return provider;
    }
}
