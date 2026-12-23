// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NCode.Coordination.Consul;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;

namespace NCode.Coordination.Tests;

public sealed class ConsulCoordinationBuilderExtensionsTests : IDisposable
{
    private static Uri Address { get; } = new("http://127.0.0.1:8500/");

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

    #region AddConsulProvider Tests

    [Fact]
    public void AddConsulProvider_NullBuilder_Throws()
    {
        ICoordinationBuilder builder = null!;

        var exception = Assert.Throws<ArgumentNullException>(() =>
            builder.AddConsulProvider(_ => { })
        );

        Assert.Equal("builder", exception.ParamName);
    }

    [Fact]
    public void AddConsulProvider_NullConfigure_Throws()
    {
        var builder = CreateBuilder();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            builder.Object.AddConsulProvider(null!)
        );

        Assert.Equal("configure", exception.ParamName);
    }

    [Fact]
    public void AddConsulProvider_NoAddress_Throws()
    {
        var builder = CreateBuilder();

        var exception = Assert.Throws<ArgumentException>(() =>
            builder.Object.AddConsulProvider(_ => { })
        );

        Assert.Equal("configure", exception.ParamName);
        Assert.StartsWith(
            ConsulCoordinationBuilderExtensions.NoAddressMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void AddConsulProvider_AddressWithAPath_Throws()
    {
        var builder = CreateBuilder();
        var addressWithAPath = new Uri("http://127.0.0.1:8500/v1/");

        var exception = Assert.Throws<ArgumentException>(() =>
            builder.Object.AddConsulProvider(options => options.Address = addressWithAPath)
        );

        Assert.Equal("configure", exception.ParamName);
        Assert.StartsWith(
            ConsulAddress.AddressMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("has space")]
    [InlineData("line\nfeed")]
    [InlineData("caf\u00E9")]
    public void AddConsulProvider_TokenWithACharacterOutsidePrintableAscii_Throws(string token)
    {
        var builder = CreateBuilder();

        var exception = Assert.Throws<ArgumentException>(() =>
            builder.Object.AddConsulProvider(options =>
            {
                options.Address = Address;
                options.Token = token;
            })
        );

        Assert.Equal("configure", exception.ParamName);
        Assert.StartsWith(
            ConsulCoordinationBuilderExtensions.TokenMessage,
            exception.Message,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(token, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddConsulProvider_TokenOf257Characters_Throws()
    {
        var builder = CreateBuilder();
        var token = new string('a', 257);

        var exception = Assert.Throws<ArgumentException>(() =>
            builder.Object.AddConsulProvider(options =>
            {
                options.Address = Address;
                options.Token = token;
            })
        );

        Assert.Equal("configure", exception.ParamName);
        Assert.StartsWith(
            ConsulCoordinationBuilderExtensions.TokenMessage,
            exception.Message,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(token, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("dc 1")]
    [InlineData("")]
    [InlineData("dc/1")]
    public void AddConsulProvider_InvalidDatacenter_Throws(string datacenter)
    {
        var builder = CreateBuilder();

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            builder.Object.AddConsulProvider(options =>
            {
                options.Address = Address;
                options.Datacenter = datacenter;
            })
        );

        Assert.Equal("configure", exception.ParamName);
        Assert.Equal(datacenter, exception.ActualValue);
        Assert.StartsWith(
            ConsulCoordinationBuilderExtensions.DatacenterMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void AddConsulProvider_DatacenterOf65Characters_Throws()
    {
        var builder = CreateBuilder();
        var datacenter = new string('d', 65);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            builder.Object.AddConsulProvider(options =>
            {
                options.Address = Address;
                options.Datacenter = datacenter;
            })
        );

        Assert.Equal("configure", exception.ParamName);
        Assert.Equal(datacenter, exception.ActualValue);
        Assert.StartsWith(
            ConsulCoordinationBuilderExtensions.DatacenterMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void AddConsulProvider_PrefixWithoutASlash_Throws()
    {
        var builder = CreateBuilder();

        var exception = Assert.Throws<ArgumentException>(() =>
            builder.Object.AddConsulProvider(options =>
            {
                options.Address = Address;
                options.KeyPrefix = "no-slash";
            })
        );

        Assert.Equal("configure", exception.ParamName);
        Assert.StartsWith(ConsulKeys.PrefixMessage, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddConsulProvider_NullProfile_Throws()
    {
        var builder = CreateBuilder();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            builder.Object.AddConsulProvider(options =>
            {
                options.Address = Address;
                options.Profile = null!;
            })
        );

        Assert.Equal("configure", exception.ParamName);
        Assert.StartsWith(
            ConsulCoordinationBuilderExtensions.NoProfileMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(9_999L)]
    [InlineData(36_000_000_000L)]
    public void AddConsulProvider_TimeoutOutOfRange_Throws(long ticks)
    {
        var builder = CreateBuilder();
        var value = TimeSpan.FromTicks(ticks);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            builder.Object.AddConsulProvider(options =>
            {
                options.Address = Address;
                options.RequestTimeout = value;
            })
        );

        Assert.Equal("configure", exception.ParamName);
        Assert.Equal(value, exception.ActualValue);
        Assert.StartsWith(
            ConsulCoordinationBuilderExtensions.RequestTimeoutMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void AddConsulProvider_AnswerLimitBelow1024_Throws()
    {
        var builder = CreateBuilder();

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            builder.Object.AddConsulProvider(options =>
            {
                options.Address = Address;
                options.MaxResponseBytes = 1_023;
            })
        );

        Assert.Equal("configure", exception.ParamName);
        Assert.Equal(1_023, exception.ActualValue);
        Assert.StartsWith(
            ConsulCoordinationBuilderExtensions.MaxResponseBytesMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void AddConsulProvider_ConflictAttemptsOutOfRange_Throws(int attempts)
    {
        var builder = CreateBuilder();
        var expected = ConsulCoordinationBuilderExtensions.MaxConflictAttemptsMessage;

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            builder.Object.AddConsulProvider(options =>
            {
                options.Address = Address;
                options.MaxConflictAttempts = attempts;
            })
        );

        Assert.Equal("configure", exception.ParamName);
        Assert.Equal(attempts, exception.ActualValue);
        Assert.StartsWith(expected, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(999L)]
    [InlineData(3_660_000L)]
    public void AddConsulProvider_SweepIntervalOutOfRange_Throws(long milliseconds)
    {
        var builder = CreateBuilder();
        var value = TimeSpan.FromMilliseconds(milliseconds);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            builder.Object.AddConsulProvider(options =>
            {
                options.Address = Address;
                options.SweepInterval = value;
            })
        );

        Assert.Equal("configure", exception.ParamName);
        Assert.Equal(value, exception.ActualValue);
        Assert.StartsWith(
            ConsulCoordinationBuilderExtensions.SweepIntervalMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(10_000L)]
    [InlineData(35_999_999_999L)]
    public async Task AddConsulProvider_TimeoutAtTheEndsOfItsRange_ReachesTheProvider(long ticks)
    {
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();
        var value = TimeSpan.FromTicks(ticks);

        builder.Object.AddConsulProvider(options =>
        {
            options.Address = Address;
            options.RequestTimeout = value;
        });

        Assert.NotNull(factory);
        var created = factory(services);
        using var provider = Assert.IsType<ConsulProvider>(created);
        Assert.Equal(value, provider.Server.Settings.RequestTimeout);
    }

    [Fact]
    public async Task AddConsulProvider_AnswerLimitOf1024_ReachesTheProvider()
    {
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();

        builder.Object.AddConsulProvider(options =>
        {
            options.Address = Address;
            options.MaxResponseBytes = 1_024;
        });

        Assert.NotNull(factory);
        var created = factory(services);
        using var provider = Assert.IsType<ConsulProvider>(created);
        Assert.Equal(1_024, provider.Server.Settings.MaxResponseBytes);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public async Task AddConsulProvider_ConflictAttemptsAtTheEndsOfTheirRange_ReachTheProvider(
        int attempts
    )
    {
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();

        builder.Object.AddConsulProvider(options =>
        {
            options.Address = Address;
            options.MaxConflictAttempts = attempts;
        });

        Assert.NotNull(factory);
        var created = factory(services);
        using var provider = Assert.IsType<ConsulProvider>(created);
        Assert.Equal(attempts, provider.Server.Settings.MaxConflictAttempts);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65)]
    public void AddConsulProvider_MessagesPerTopicOutOfRange_Throws(int messages)
    {
        var builder = CreateBuilder();
        var expected = ConsulCoordinationBuilderExtensions.MessagesPerTopicMessage;

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            builder.Object.AddConsulProvider(options =>
            {
                options.Address = Address;
                options.MessagesPerTopic = messages;
            })
        );

        Assert.Equal("configure", exception.ParamName);
        Assert.Equal(messages, exception.ActualValue);
        Assert.StartsWith(expected, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(64)]
    public async Task AddConsulProvider_MessagesPerTopicAtTheEndsOfTheirRange_ReachTheProvider(
        int messages
    )
    {
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();

        builder.Object.AddConsulProvider(options =>
        {
            options.Address = Address;
            options.MessagesPerTopic = messages;
        });

        Assert.NotNull(factory);
        var created = factory(services);
        using var provider = Assert.IsType<ConsulProvider>(created);
        Assert.Equal(messages, provider.Server.Settings.MessagesPerTopic);
    }

    [Theory]
    [InlineData(1_000L)]
    [InlineData(3_600_000L)]
    public async Task AddConsulProvider_SweepIntervalAtTheEndsOfItsRange_ReachesTheProvider(
        long milliseconds
    )
    {
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();
        var value = TimeSpan.FromMilliseconds(milliseconds);

        builder.Object.AddConsulProvider(options =>
        {
            options.Address = Address;
            options.SweepInterval = value;
        });

        Assert.NotNull(factory);
        var created = factory(services);
        using var provider = Assert.IsType<ConsulProvider>(created);
        Assert.Equal(value, provider.Server.Settings.SweepInterval);
        Assert.NotNull(provider.Sweeper);
    }

    [Fact]
    public async Task AddConsulProvider_InfiniteSweepInterval_MakesNoSweeper()
    {
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();

        builder.Object.AddConsulProvider(options =>
        {
            options.Address = Address;
            options.SweepInterval = Timeout.InfiniteTimeSpan;
        });

        Assert.NotNull(factory);
        var created = factory(services);
        using var provider = Assert.IsType<ConsulProvider>(created);
        Assert.Null(provider.Sweeper);
    }

    [Fact]
    public async Task AddConsulProvider_TokenAndDatacenterAtTheirLongest_ReachTheProvider()
    {
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();
        var token = new string('~', 256);
        var datacenter = new string('d', 64);

        builder.Object.AddConsulProvider(options =>
        {
            options.Address = Address;
            options.Token = token;
            options.Datacenter = datacenter;
        });

        Assert.NotNull(factory);
        var created = factory(services);
        using var provider = Assert.IsType<ConsulProvider>(created);
        Assert.Equal(token, provider.Server.Settings.Token);
        Assert.Equal(datacenter, provider.Server.Settings.Datacenter);
    }

    [Fact]
    public async Task AddConsulProvider_EmptyToken_MeansNoToken()
    {
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();

        builder.Object.AddConsulProvider(options =>
        {
            options.Address = Address;
            options.Token = string.Empty;
        });

        Assert.NotNull(factory);
        var created = factory(services);
        using var provider = Assert.IsType<ConsulProvider>(created);
        Assert.Null(provider.Server.Settings.Token);
    }

    [Fact]
    public async Task AddConsulProvider_Defaults_AddsTheClusterProvider()
    {
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();

        var result = builder.Object.AddConsulProvider(options => options.Address = Address);

        Assert.Same(builder.Object, result);
        Assert.NotNull(factory);
        var created = factory(services);
        using var provider = Assert.IsType<ConsulProvider>(created);
        Assert.Equal("consul", provider.Declaration.Provider);
        Assert.Equal("consul-cluster", provider.Declaration.Profile);
        Assert.Equal(ConsulKeys.DefaultPrefix, provider.Keys.Prefix);
        var settings = provider.Server.Settings;
        Assert.Equal("http://127.0.0.1:8500/", settings.Address.OriginalString);
        Assert.Equal(ConsulKeys.DefaultPrefix, settings.KeyPrefix);
        Assert.Null(settings.Token);
        Assert.Null(settings.Datacenter);
        var expectedTimeout = TimeSpan.FromSeconds(10);
        Assert.Equal(expectedTimeout, settings.RequestTimeout);
        Assert.Equal(16_777_216, settings.MaxResponseBytes);
        Assert.Equal(8, settings.MaxConflictAttempts);
        Assert.Equal(16, settings.MessagesPerTopic);
        var expectedSweep = TimeSpan.FromSeconds(5);
        Assert.Equal(expectedSweep, settings.SweepInterval);
        Assert.False(settings.AllowUnencryptedConnections);
    }

    [Fact]
    public async Task AddConsulProvider_EverySetting_ReachesTheProvider()
    {
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();
        var handler = new RecordingHandler();
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        IServiceProvider? received = null;
        var address = new Uri("https://consul.invalid:8501");
        var requestTimeout = TimeSpan.FromSeconds(3);
        var sweepInterval = TimeSpan.FromSeconds(30);

        builder.Object.AddConsulProvider(options =>
        {
            options.Address = address;
            options.Token = "consul-secret";
            options.Datacenter = "dc-1_a";
            options.KeyPrefix = "tenant/";
            options.HttpClient = s =>
            {
                received = s;
                return client;
            };
            options.Profile = ConsulProfiles.SingleServer;
            options.AllowUnencryptedConnections = true;
            options.RequestTimeout = requestTimeout;
            options.MaxResponseBytes = 20 << 20;
            options.MaxConflictAttempts = 3;
            options.MessagesPerTopic = 5;
            options.SweepInterval = sweepInterval;
        });

        Assert.NotNull(factory);
        var created = factory(services);
        using var provider = Assert.IsType<ConsulProvider>(created);
        Assert.Same(services, received);
        Assert.Equal("consul-single-server", provider.Declaration.Profile);
        Assert.Equal("tenant/", provider.Keys.Prefix);
        var settings = provider.Server.Settings;
        Assert.Equal("https://consul.invalid:8501/", settings.Address.OriginalString);
        Assert.Equal("tenant/", settings.KeyPrefix);
        Assert.Equal("consul-secret", settings.Token);
        Assert.Equal("dc-1_a", settings.Datacenter);
        Assert.Equal(requestTimeout, settings.RequestTimeout);
        Assert.Equal(20 << 20, settings.MaxResponseBytes);
        Assert.Equal(3, settings.MaxConflictAttempts);
        Assert.Equal(5, settings.MessagesPerTopic);
        Assert.Equal(sweepInterval, settings.SweepInterval);
        Assert.True(settings.AllowUnencryptedConnections);
    }

    [Fact]
    public async Task AddConsulProvider_HostClient_KeepsWorkingAfterTheProviderIsDisposed()
    {
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();
        var handler = new RecordingHandler();
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        builder.Object.AddConsulProvider(options =>
        {
            options.Address = Address;
            options.HttpClient = _ => client;
        });
        Assert.NotNull(factory);
        var created = factory(services);
        var provider = Assert.IsType<ConsulProvider>(created);

        await provider.DisposeAsync();

        var exception = Record.Exception(client.CancelPendingRequests);
        Assert.Null(exception);
    }

    [Fact]
    public async Task AddConsulProvider_PlainHttpToARemoteHost_ProbeThrowsUnsupported()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();
        var remoteAddress = new Uri("http://consul.invalid:8500");

        builder.Object.AddConsulProvider(options => options.Address = remoteAddress);

        Assert.NotNull(factory);
        var created = factory(services);
        using var provider = Assert.IsType<ConsulProvider>(created);
        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            provider.ProbeAsync(cancellationToken).AsTask()
        );
        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Equal(ConsulAddress.UnencryptedMessage, exception.Message);
    }

    [Fact]
    public async Task AddConsulProvider_PlainHttpToARemoteHostWithAToken_ProbeSendsNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        var builder = CreateBuilder(f => factory = f);
        await using var services = new ServiceCollection().BuildServiceProvider();
        var handler = new RecordingHandler();
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var remoteAddress = new Uri("http://consul.invalid:8500");

        builder.Object.AddConsulProvider(options =>
        {
            options.Address = remoteAddress;
            options.Token = "consul-secret";
            options.HttpClient = _ => client;
        });

        Assert.NotNull(factory);
        var created = factory(services);
        using var provider = Assert.IsType<ConsulProvider>(created);
        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            provider.ProbeAsync(cancellationToken).AsTask()
        );
        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Equal(ConsulAddress.UnencryptedMessage, exception.Message);
        Assert.Empty(handler.Uris);
    }

    #endregion

    #region RequestTimeoutMessage Property Tests

    [Fact]
    public void RequestTimeoutMessage_Always_NamesTheBoundsOfTheTimeout()
    {
        var message = ConsulCoordinationBuilderExtensions.RequestTimeoutMessage;

        Assert.Equal(
            "ConsulProviderOptions.RequestTimeout is at least 1 millisecond and less than 1 hour.",
            message
        );
    }

    #endregion

    #region MaxResponseBytesMessage Property Tests

    [Fact]
    public void MaxResponseBytesMessage_Always_NamesTheLeastLimit()
    {
        var message = ConsulCoordinationBuilderExtensions.MaxResponseBytesMessage;

        Assert.Equal("ConsulProviderOptions.MaxResponseBytes is at least 1,024.", message);
    }

    #endregion

    #region MaxConflictAttemptsMessage Property Tests

    [Fact]
    public void MaxConflictAttemptsMessage_Always_NamesTheBoundsOfTheAttempts()
    {
        const string expected = "ConsulProviderOptions.MaxConflictAttempts is 1 to 100.";

        var message = ConsulCoordinationBuilderExtensions.MaxConflictAttemptsMessage;

        Assert.Equal(expected, message);
    }

    #endregion

    #region MessagesPerTopicMessage Property Tests

    [Fact]
    public void MessagesPerTopicMessage_Always_NamesTheBoundsOfTheMessages()
    {
        const string expected = "ConsulProviderOptions.MessagesPerTopic is 1 to 64.";

        var message = ConsulCoordinationBuilderExtensions.MessagesPerTopicMessage;

        Assert.Equal(expected, message);
    }

    #endregion

    #region TokenMessage Property Tests

    [Fact]
    public void TokenMessage_Always_NamesTheLengthOfTheToken()
    {
        var message = ConsulCoordinationBuilderExtensions.TokenMessage;

        Assert.Equal(
            "ConsulProviderOptions.Token is 1 to 256 printable ASCII characters with no space.",
            message
        );
    }

    #endregion

    #region DatacenterMessage Property Tests

    [Fact]
    public void DatacenterMessage_Always_NamesTheLengthOfTheDatacenter()
    {
        var message = ConsulCoordinationBuilderExtensions.DatacenterMessage;

        Assert.Equal(
            "ConsulProviderOptions.Datacenter is 1 to 64 letters, digits, '-' and '_'.",
            message
        );
    }

    #endregion

    #region SweepIntervalMessage Property Tests

    [Fact]
    public void SweepIntervalMessage_Always_NamesTheBoundsOfTheInterval()
    {
        var message = ConsulCoordinationBuilderExtensions.SweepIntervalMessage;

        Assert.Equal(
            "ConsulProviderOptions.SweepInterval is at least 1 second and at most 1 hour, or Timeout.InfiniteTimeSpan to turn the sweep off.",
            message
        );
    }

    #endregion

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<Uri> Uris { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            var uri = request.RequestUri
                ?? throw new InvalidOperationException("The request has no URI.");
            Uris.Add(uri);

            var response = new HttpResponseMessage(HttpStatusCode.InternalServerError);
            return Task.FromResult(response);
        }
    }
}
