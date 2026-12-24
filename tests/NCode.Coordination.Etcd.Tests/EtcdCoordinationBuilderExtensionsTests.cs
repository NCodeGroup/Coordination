// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NCode.Coordination.Etcd;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Server;

namespace NCode.Coordination.Tests;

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
    public void AddEtcdProvider_NullBuilder_Throws()
    {
        ICoordinationBuilder builder = null!;

        var exception = Assert.Throws<ArgumentNullException>(() =>
            builder.AddEtcdProvider(_ => { })
        );

        Assert.Equal("builder", exception.ParamName);
    }

    [Fact]
    public void AddEtcdProvider_NullConfigure_Throws()
    {
        var builder = CreateBuilder();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            builder.Object.AddEtcdProvider(null!)
        );

        Assert.Equal("configure", exception.ParamName);
    }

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
        var endpointWithAPath = new Uri("http://127.0.0.1:2379/v3/");

        var exception = Assert.Throws<ArgumentException>(() =>
            builder.Object.AddEtcdProvider(options => options.Endpoints.Add(endpointWithAPath))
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
    [InlineData(9_999L)]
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

    [Theory]
    [InlineData(0L)]
    [InlineData(9_999_999L)]
    [InlineData(36_000_000_000L)]
    public void AddEtcdProvider_WatchCheckIntervalOutOfRange_Throws(long ticks)
    {
        var builder = CreateBuilder();
        var value = TimeSpan.FromTicks(ticks);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            builder.Object.AddEtcdProvider(options =>
            {
                options.Endpoints.Add(Endpoint);
                options.WatchCheckInterval = value;
            })
        );

        Assert.Equal("configure", exception.ParamName);
        Assert.Equal(value, exception.ActualValue);
        Assert.StartsWith(
            EtcdCoordinationBuilderExtensions.WatchCheckIntervalMessage,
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
    public void AddEtcdProvider_AnswerLimitBelow1024_Throws()
    {
        var builder = CreateBuilder();

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            builder.Object.AddEtcdProvider(options =>
            {
                options.Endpoints.Add(Endpoint);
                options.MaxResponseBytes = 1_023;
            })
        );

        Assert.Equal("configure", exception.ParamName);
        Assert.Equal(1_023, exception.ActualValue);
        Assert.StartsWith(
            EtcdCoordinationBuilderExtensions.MaxResponseBytesMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void AddEtcdProvider_ConflictAttemptsOutOfRange_Throws(int attempts)
    {
        var builder = CreateBuilder();

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            builder.Object.AddEtcdProvider(options =>
            {
                options.Endpoints.Add(Endpoint);
                options.MaxConflictAttempts = attempts;
            })
        );

        Assert.Equal("configure", exception.ParamName);
        Assert.Equal(attempts, exception.ActualValue);
        Assert.StartsWith(
            EtcdCoordinationBuilderExtensions.MaxConflictAttemptsMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public async Task AddEtcdProvider_ConflictAttemptsAtTheEndsOfTheirRange_ReachTheProvider(
        int attempts
    )
    {
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();

        builder.Object.AddEtcdProvider(options =>
        {
            options.Endpoints.Add(Endpoint);
            options.MaxConflictAttempts = attempts;
        });

        Assert.NotNull(factory);
        var created = factory(services);
        using var provider = Assert.IsType<EtcdProvider>(created);
        Assert.Equal(attempts, provider.Server.Settings.MaxConflictAttempts);
    }

    [Fact]
    public async Task AddEtcdProvider_AnswerLimitOf1024_ReachesTheProvider()
    {
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();

        builder.Object.AddEtcdProvider(options =>
        {
            options.Endpoints.Add(Endpoint);
            options.MaxResponseBytes = 1_024;
        });

        Assert.NotNull(factory);
        var created = factory(services);
        using var provider = Assert.IsType<EtcdProvider>(created);
        Assert.Equal(1_024, provider.Server.Settings.MaxResponseBytes);
    }

    [Theory]
    [InlineData(10_000L)]
    [InlineData(35_999_999_999L)]
    public async Task AddEtcdProvider_TimeoutAtTheEndsOfItsRange_ReachesTheProvider(long ticks)
    {
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();
        var value = TimeSpan.FromTicks(ticks);

        builder.Object.AddEtcdProvider(options =>
        {
            options.Endpoints.Add(Endpoint);
            options.RequestTimeout = value;
        });

        Assert.NotNull(factory);
        var created = factory(services);
        using var provider = Assert.IsType<EtcdProvider>(created);
        Assert.Equal(value, provider.Server.Settings.RequestTimeout);
    }

    [Theory]
    [InlineData(10_000_000L)]
    [InlineData(35_999_999_999L)]
    public async Task AddEtcdProvider_WatchCheckIntervalAtTheEndsOfItsRange_ReachesTheProvider(
        long ticks
    )
    {
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();
        var value = TimeSpan.FromTicks(ticks);

        builder.Object.AddEtcdProvider(options =>
        {
            options.Endpoints.Add(Endpoint);
            options.WatchCheckInterval = value;
        });

        Assert.NotNull(factory);
        var created = factory(services);
        using var provider = Assert.IsType<EtcdProvider>(created);
        Assert.Equal(value, provider.Server.Settings.WatchCheckInterval);
    }

    [Fact]
    public async Task AddEtcdProvider_LimitOf1024_ReachesTheProvider()
    {
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();

        builder.Object.AddEtcdProvider(options =>
        {
            options.Endpoints.Add(Endpoint);
            options.MaxRequestBytes = 1_024;
        });

        Assert.NotNull(factory);
        var created = factory(services);
        using var provider = Assert.IsType<EtcdProvider>(created);
        Assert.Equal(1_024, provider.Server.Settings.MaxRequestBytes);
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
        var created = factory(services);
        using var provider = Assert.IsType<EtcdProvider>(created);
        Assert.Equal("etcd", provider.Declaration.Provider);
        Assert.Equal("etcd-cluster", provider.Declaration.Profile);
        Assert.Equal(EtcdKeys.DefaultPrefix, provider.Keys.Prefix);
        var settings = provider.Server.Settings;
        var endpoint = Assert.Single(settings.Endpoints);
        Assert.Equal("http://127.0.0.1:2379/", endpoint.OriginalString);
        Assert.Equal(EtcdKeys.DefaultPrefix, settings.KeyPrefix);
        var expectedTimeout = TimeSpan.FromSeconds(10);
        Assert.Equal(expectedTimeout, settings.RequestTimeout);
        Assert.Equal(1_572_864, settings.MaxRequestBytes);
        Assert.Equal(16_777_216, settings.MaxResponseBytes);
        Assert.Equal(8, settings.MaxConflictAttempts);
        var expectedInterval = TimeSpan.FromSeconds(30);
        Assert.Equal(expectedInterval, settings.WatchCheckInterval);
        Assert.False(settings.AllowUnencryptedConnections);
    }

    [Fact]
    public async Task AddEtcdProvider_AHostLoggerFactory_CreatesTheLoggerOfEachComponentFromIt()
    {
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        string[] categories =
        [
            "NCode.Coordination.Etcd.Watches.EtcdWatches",
            "NCode.Coordination.Etcd.Tallies.EtcdTurns",
            "NCode.Coordination.Etcd.Sessions.EtcdSessionService",
        ];
        var loggerFactory = Mocks.Create<ILoggerFactory>();
        foreach (var category in categories)
        {
            loggerFactory
                .Setup(x => x.CreateLogger(category))
                .Returns(NullLogger.Instance)
                .Verifiable();
        }

        await using var services = new ServiceCollection()
            .AddSingleton(loggerFactory.Object)
            .BuildServiceProvider();

        builder.Object.AddEtcdProvider(options => options.Endpoints.Add(Endpoint));

        Assert.NotNull(factory);
        var created = factory(services);
        using var provider = Assert.IsType<EtcdProvider>(created);
        foreach (var category in categories)
        {
            loggerFactory.Verify(x => x.CreateLogger(category), Times.Once);
        }
    }

    [Fact]
    public async Task AddEtcdProvider_EverySetting_ReachesTheProvider()
    {
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();
        var handler = new RecordingHandler();
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        IServiceProvider? received = null;
        var endpointA = new Uri("https://etcd-a.invalid:2379");
        var endpointB = new Uri("https://etcd-b.invalid:2379/");
        var requestTimeout = TimeSpan.FromSeconds(3);
        var watchCheckInterval = TimeSpan.FromSeconds(5);

        builder.Object.AddEtcdProvider(options =>
        {
            options.Endpoints.Add(endpointA);
            options.Endpoints.Add(endpointB);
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
            options.RequestTimeout = requestTimeout;
            options.MaxRequestBytes = 10 << 20;
            options.MaxResponseBytes = 20 << 20;
            options.WatchCheckInterval = watchCheckInterval;
        });

        Assert.NotNull(factory);
        var created = factory(services);
        using var provider = Assert.IsType<EtcdProvider>(created);
        Assert.Same(services, received);
        Assert.Equal("etcd-single-member", provider.Declaration.Profile);
        Assert.Equal("tenant/", provider.Keys.Prefix);
        var settings = provider.Server.Settings;
        Assert.Collection(
            settings.Endpoints,
            x => Assert.Equal("https://etcd-a.invalid:2379/", x.OriginalString),
            x => Assert.Equal("https://etcd-b.invalid:2379/", x.OriginalString)
        );
        Assert.Equal("tenant/", settings.KeyPrefix);
        Assert.Equal(requestTimeout, settings.RequestTimeout);
        Assert.Equal(10 << 20, settings.MaxRequestBytes);
        Assert.Equal(20 << 20, settings.MaxResponseBytes);
        Assert.Equal(watchCheckInterval, settings.WatchCheckInterval);
        Assert.True(settings.AllowUnencryptedConnections);
    }

    [Fact]
    public async Task AddEtcdProvider_UserAndTwoEndpoints_ProbeAuthenticatesTheUserAtTheFirst()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();
        var handler = new RecordingHandler();
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var endpointA = new Uri("https://etcd-a.invalid:2379");
        var endpointB = new Uri("https://etcd-b.invalid:2379/");
        builder.Object.AddEtcdProvider(options =>
        {
            options.Endpoints.Add(endpointA);
            options.Endpoints.Add(endpointB);
            options.UserName = "etcd-user";
            options.Password = "etcd-secret";
            options.HttpClient = _ => client;
        });
        Assert.NotNull(factory);
        var created = factory(services);
        using var provider = Assert.IsType<EtcdProvider>(created);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            provider.ProbeAsync(cancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Equal(
            "The etcd member runs release '', and the provider needs etcd 3.5.0 or later.",
            exception.Message
        );
        Assert.Collection(
            handler.Uris,
            x => Assert.Equal("https://etcd-a.invalid:2379/v3/auth/authenticate", x.OriginalString),
            x => Assert.Equal("https://etcd-a.invalid:2379/v3/maintenance/status", x.OriginalString)
        );
        Assert.Contains("\"name\":\"etcd-user\"", handler.Bodies[0], StringComparison.Ordinal);
        Assert.Contains(
            "\"password\":\"etcd-secret\"",
            handler.Bodies[0],
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AddEtcdProvider_HostClient_KeepsWorkingAfterTheProviderIsDisposed()
    {
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();
        var handler = new RecordingHandler();
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        builder.Object.AddEtcdProvider(options =>
        {
            options.Endpoints.Add(Endpoint);
            options.HttpClient = _ => client;
        });
        Assert.NotNull(factory);
        var created = factory(services);
        var provider = Assert.IsType<EtcdProvider>(created);

        await provider.DisposeAsync();

        var exception = Record.Exception(client.CancelPendingRequests);
        Assert.Null(exception);
    }

    [Fact]
    public async Task AddEtcdProvider_PlainHttpToARemoteHost_ProbeThrowsUnsupported()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();

        var remoteEndpoint = new Uri("http://etcd.invalid:2379");

        builder.Object.AddEtcdProvider(options => options.Endpoints.Add(remoteEndpoint));

        Assert.NotNull(factory);
        var created = factory(services);
        using var provider = Assert.IsType<EtcdProvider>(created);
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
        var remoteEndpoint = new Uri("http://etcd.invalid:2379");

        builder.Object.AddEtcdProvider(options =>
        {
            options.Endpoints.Add(remoteEndpoint);
            options.UserName = "etcd-user";
            options.Password = "etcd-secret";
            options.HttpClient = _ => client;
        });

        Assert.NotNull(factory);
        var created = factory(services);
        using var provider = Assert.IsType<EtcdProvider>(created);
        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            provider.ProbeAsync(cancellationToken).AsTask()
        );
        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Equal(EtcdEndpoints.UnencryptedMessage, exception.Message);
        Assert.Empty(handler.Uris);
    }

    #endregion

    #region RequestTimeoutMessage Property Tests

    [Fact]
    public void RequestTimeoutMessage_Always_NamesTheBoundsOfTheTimeout()
    {
        var message = EtcdCoordinationBuilderExtensions.RequestTimeoutMessage;

        Assert.Equal(
            "EtcdProviderOptions.RequestTimeout is at least 1 millisecond and less than 1 hour.",
            message
        );
    }

    #endregion

    #region WatchCheckIntervalMessage Property Tests

    [Fact]
    public void WatchCheckIntervalMessage_Always_NamesTheBoundsOfTheInterval()
    {
        var message = EtcdCoordinationBuilderExtensions.WatchCheckIntervalMessage;

        Assert.Equal(
            "EtcdProviderOptions.WatchCheckInterval is at least 1 second and less than 1 hour.",
            message
        );
    }

    #endregion

    #region MaxRequestBytesMessage Property Tests

    [Fact]
    public void MaxRequestBytesMessage_Always_NamesTheLeastLimit()
    {
        var message = EtcdCoordinationBuilderExtensions.MaxRequestBytesMessage;

        Assert.Equal("EtcdProviderOptions.MaxRequestBytes is at least 1,024.", message);
    }

    #endregion

    #region MaxConflictAttemptsMessage Property Tests

    [Fact]
    public void MaxConflictAttemptsMessage_Always_NamesTheRangeOfAttempts()
    {
        var message = EtcdCoordinationBuilderExtensions.MaxConflictAttemptsMessage;

        Assert.Equal("EtcdProviderOptions.MaxConflictAttempts is 1 to 100.", message);
    }

    #endregion

    #region MaxResponseBytesMessage Property Tests

    [Fact]
    public void MaxResponseBytesMessage_Always_NamesTheLeastLimit()
    {
        var message = EtcdCoordinationBuilderExtensions.MaxResponseBytesMessage;

        Assert.Equal("EtcdProviderOptions.MaxResponseBytes is at least 1,024.", message);
    }

    #endregion

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private static UTF8Encoding StrictUtf8 { get; } = new(false, true);

        public List<Uri> Uris { get; } = [];

        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            var uri = request.RequestUri
                ?? throw new InvalidOperationException("The request has no URI.");
            Uris.Add(uri);
            var body = request.Content is { } content
                ? await content.ReadAsStringAsync(cancellationToken)
                : string.Empty;
            Bodies.Add(body);

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"token":"t"}""", StrictUtf8, "application/json"),
            };
        }
    }
}
