// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace NCode.Coordination.Site.Tests;

// Holds the samples that the documentation site's provider pages show, so it mirrors no single type.
public sealed class ProviderSamples
{
    #region AddInProcessProvider Tests

    [Fact]
    public void AddInProcessProvider_WhenBoundOnASingleNode_RegistersTheLeaseService()
    {
        // begin-snippet: InProcessProvider
        var builder = Host.CreateApplicationBuilder();
        var binding = new ProviderBinding(InProcessCoordinationBuilderExtensions.ProviderName);
        builder.Services.AddCoordination(coordination =>
            coordination.AddInProcessProvider().Bind(binding).UseSingleNode()
        );
        // end-snippet

        AssertRegistersTheLeaseService(builder);
    }

    #endregion

    #region AddRespProvider Tests

    [Fact]
    public void AddRespProvider_WhenBound_RegistersTheLeaseService()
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

        AssertRegistersTheLeaseService(builder);
    }

    #endregion

    #region AddPostgreSqlProvider Tests

    [Fact]
    public void AddPostgreSqlProvider_WhenBound_RegistersTheLeaseService()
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

        AssertRegistersTheLeaseService(builder);
    }

    #endregion

    #region AddEtcdProvider Tests

    [Fact]
    public void AddEtcdProvider_WhenBound_RegistersTheLeaseService()
    {
        // begin-snippet: EtcdProvider
        var builder = Host.CreateApplicationBuilder();
        var endpoint = new Uri("https://etcd-0.internal:2379");
        var binding = new ProviderBinding(EtcdCoordinationBuilderExtensions.ProviderName);
        builder.Services.AddCoordination(coordination =>
            coordination.AddEtcdProvider(etcd => etcd.Endpoints.Add(endpoint)).Bind(binding)
        );
        // end-snippet

        AssertRegistersTheLeaseService(builder);
    }

    #endregion

    #region AddConsulProvider Tests

    [Fact]
    public void AddConsulProvider_WhenBound_RegistersTheLeaseService()
    {
        // begin-snippet: ConsulProvider
        var builder = Host.CreateApplicationBuilder();
        var address = new Uri("https://consul.internal:8501");
        var binding = new ProviderBinding(ConsulCoordinationBuilderExtensions.ProviderName);
        builder.Services.AddCoordination(coordination =>
            coordination.AddConsulProvider(consul => consul.Address = address).Bind(binding)
        );
        // end-snippet

        AssertRegistersTheLeaseService(builder);
    }

    #endregion

    #region Bind Tests

    [Fact]
    public void Bind_WhenAKeyspaceHasItsOwnProvider_RegistersTheLeaseService()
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

        AssertRegistersTheLeaseService(builder);
    }

    #endregion

    private static void AssertRegistersTheLeaseService(HostApplicationBuilder builder)
    {
        using var host = builder.Build();
        var leases = host.Services.GetRequiredService<ILeaseService>();
        Assert.NotNull(leases);
    }
}
