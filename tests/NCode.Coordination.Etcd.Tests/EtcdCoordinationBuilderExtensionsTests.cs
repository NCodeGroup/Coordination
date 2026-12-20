// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;
using Moq;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Server;

namespace NCode.Coordination.Etcd.Tests;

public sealed class EtcdCoordinationBuilderExtensionsTests : IDisposable
{
    private static Uri Endpoint { get; } = new("http://127.0.0.1:2379/");

    private static Func<IServiceProvider, ICoordinationProvider> AnyFactory =>
        It.IsAny<Func<IServiceProvider, ICoordinationProvider>>();

    private MockRepository Mocks { get; } = new(MockBehavior.Strict);

    public void Dispose() => Mocks.Verify();

    private Mock<ICoordinationBuilder> CreateBuilder(
        Action<Func<IServiceProvider, ICoordinationProvider>>? capture = null
    )
    {
        var builder = Mocks.Create<ICoordinationBuilder>();
        if (capture is not null)
        {
            builder
                .Setup(x => x.AddProvider(AnyFactory))
                .Callback(capture)
                .Returns(builder.Object)
                .Verifiable();
        }

        return builder;
    }

    #region AddEtcdProvider Tests

    [Fact]
    public void AddEtcdProvider_NoEndpoint_Throws()
    {
        var builder = CreateBuilder();

        var exception = Assert.Throws<ArgumentException>(() =>
            builder.Object.AddEtcdProvider(_ => { })
        );

        Assert.Equal("configure", exception.ParamName);
        Assert.StartsWith(
            EtcdCoordinationBuilderExtensions.NoEndpointMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void AddEtcdProvider_EndpointWithAPath_Throws()
    {
        var builder = CreateBuilder();

        var exception = Assert.Throws<ArgumentException>(() =>
            builder.Object.AddEtcdProvider(options =>
                options.Endpoints.Add(new Uri("http://127.0.0.1:2379/v3/"))
            )
        );

        Assert.Equal("configure", exception.ParamName);
        Assert.StartsWith(
            EtcdEndpoints.EndpointMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("user", null)]
    [InlineData("user", "")]
    [InlineData(null, "secret")]
    [InlineData("", "secret")]
    public void AddEtcdProvider_OneOfTheUserNameAndThePassword_Throws(
        string? userName,
        string? password
    )
    {
        var builder = CreateBuilder();

        var exception = Assert.Throws<ArgumentException>(() =>
            builder.Object.AddEtcdProvider(options =>
            {
                options.Endpoints.Add(Endpoint);
                options.UserName = userName;
                options.Password = password;
            })
        );

        Assert.Equal("configure", exception.ParamName);
        Assert.StartsWith(
            EtcdCoordinationBuilderExtensions.CredentialsMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void AddEtcdProvider_PrefixWithoutASlash_Throws()
    {
        var builder = CreateBuilder();

        var exception = Assert.Throws<ArgumentException>(() =>
            builder.Object.AddEtcdProvider(options =>
            {
                options.Endpoints.Add(Endpoint);
                options.KeyPrefix = "no-slash";
            })
        );

        Assert.Equal("configure", exception.ParamName);
        Assert.StartsWith(EtcdKeys.PrefixMessage, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddEtcdProvider_NullProfile_Throws()
    {
        var builder = CreateBuilder();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            builder.Object.AddEtcdProvider(options =>
            {
                options.Endpoints.Add(Endpoint);
                options.Profile = null!;
            })
        );

        Assert.Equal("profile", exception.ParamName);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(36_000_000_000L)]
    public void AddEtcdProvider_TimeoutOutOfRange_Throws(long ticks)
    {
        var builder = CreateBuilder();
        var value = TimeSpan.FromTicks(ticks);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            builder.Object.AddEtcdProvider(options =>
            {
                options.Endpoints.Add(Endpoint);
                options.RequestTimeout = value;
            })
        );

        Assert.Equal("configure", exception.ParamName);
        Assert.Equal(value, exception.ActualValue);
        Assert.StartsWith(
            EtcdCoordinationBuilderExtensions.RequestTimeoutMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void AddEtcdProvider_LimitBelow1024_Throws()
    {
        var builder = CreateBuilder();

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            builder.Object.AddEtcdProvider(options =>
            {
                options.Endpoints.Add(Endpoint);
                options.MaxRequestBytes = 1_023;
            })
        );

        Assert.Equal("configure", exception.ParamName);
        Assert.Equal(1_023, exception.ActualValue);
        Assert.StartsWith(
            EtcdCoordinationBuilderExtensions.MaxRequestBytesMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AddEtcdProvider_Defaults_AddsTheClusterProvider()
    {
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();

        var result = builder.Object.AddEtcdProvider(options => options.Endpoints.Add(Endpoint));

        Assert.Same(builder.Object, result);
        Assert.NotNull(factory);
        using var provider = Assert.IsType<EtcdProvider>(factory(services));
        Assert.Equal("etcd", provider.Declaration.Provider);
        Assert.Equal("etcd-cluster", provider.Declaration.Profile);
        Assert.Equal(EtcdKeys.DefaultPrefix, provider.Keys.Prefix);
        var settings = provider.Server.Settings;
        Assert.Equal([Endpoint], settings.Endpoints);
        Assert.Equal(EtcdKeys.DefaultPrefix, settings.KeyPrefix);
        Assert.Equal(TimeSpan.FromSeconds(10), settings.RequestTimeout);
        Assert.Equal(1_572_864, settings.MaxRequestBytes);
        Assert.False(settings.AllowUnencryptedConnections);
    }

    [Fact]
    public async Task AddEtcdProvider_EverySetting_ReachesTheProvider()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();
        var handler = new RecordingHandler();
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        IServiceProvider? received = null;

        builder.Object.AddEtcdProvider(options =>
        {
            options.Endpoints.Add(new Uri("https://etcd-a.invalid:2379"));
            options.Endpoints.Add(new Uri("https://etcd-b.invalid:2379/"));
            options.UserName = "etcd-user";
            options.Password = "etcd-secret";
            options.KeyPrefix = "tenant/";
            options.HttpClient = s =>
            {
                received = s;
                return client;
            };
            options.Profile = EtcdProfiles.SingleMember;
            options.AllowUnencryptedConnections = true;
            options.RequestTimeout = TimeSpan.FromSeconds(3);
            options.MaxRequestBytes = 10 << 20;
        });

        Assert.NotNull(factory);
        var provider = Assert.IsType<EtcdProvider>(factory(services));
        Assert.Same(services, received);
        Assert.Equal("etcd-single-member", provider.Declaration.Profile);
        Assert.Equal("tenant/", provider.Keys.Prefix);
        var settings = provider.Server.Settings;
        Assert.Equal(
            [new Uri("https://etcd-a.invalid:2379/"), new Uri("https://etcd-b.invalid:2379/")],
            settings.Endpoints
        );
        Assert.Equal("tenant/", settings.KeyPrefix);
        Assert.Equal(TimeSpan.FromSeconds(3), settings.RequestTimeout);
        Assert.Equal(10 << 20, settings.MaxRequestBytes);
        Assert.True(settings.AllowUnencryptedConnections);

        await Assert.ThrowsAsync<CoordinationException>(() =>
            provider.ProbeAsync(cancellationToken).AsTask()
        );
        Assert.Equal(new Uri("https://etcd-a.invalid:2379/v3/auth/authenticate"), handler.Uris[0]);
        Assert.Contains("\"name\":\"etcd-user\"", handler.Bodies[0], StringComparison.Ordinal);
        Assert.Contains(
            "\"password\":\"etcd-secret\"",
            handler.Bodies[0],
            StringComparison.Ordinal
        );

        await provider.DisposeAsync();

        client.CancelPendingRequests();
    }

    [Fact]
    public async Task AddEtcdProvider_PlainHttpToARemoteHost_ProbeThrowsUnsupported()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();

        builder.Object.AddEtcdProvider(options =>
            options.Endpoints.Add(new Uri("http://etcd.invalid:2379"))
        );

        Assert.NotNull(factory);
        using var provider = Assert.IsType<EtcdProvider>(factory(services));
        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            provider.ProbeAsync(cancellationToken).AsTask()
        );
        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Equal(EtcdEndpoints.UnencryptedMessage, exception.Message);
    }

    [Fact]
    public async Task AddEtcdProvider_PlainHttpToARemoteHostWithAUser_ProbeSendsNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();
        var handler = new RecordingHandler();
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };

        builder.Object.AddEtcdProvider(options =>
        {
            options.Endpoints.Add(new Uri("http://etcd.invalid:2379"));
            options.UserName = "etcd-user";
            options.Password = "etcd-secret";
            options.HttpClient = _ => client;
        });

        Assert.NotNull(factory);
        using var provider = Assert.IsType<EtcdProvider>(factory(services));
        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            provider.ProbeAsync(cancellationToken).AsTask()
        );
        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Equal(EtcdEndpoints.UnencryptedMessage, exception.Message);
        Assert.Empty(handler.Uris);
    }

    #endregion

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<Uri> Uris { get; } = [];

        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            Uris.Add(
                request.RequestUri ?? throw new InvalidOperationException("The request has no URI.")
            );
            Bodies.Add(
                request.Content is { } content
                    ? await content.ReadAsStringAsync(cancellationToken)
                    : string.Empty
            );

            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""{"token":"t"}"""),
            };
        }
    }
}
