// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tests.Servers;
using static NCode.Coordination.Consul.Tests.Servers.ConsulTestScope;

namespace NCode.Coordination.Consul.Tests;

public sealed class ConsulProviderTests(ConsulServers servers)
{
    private static Uri ClosedAddress { get; } = new("http://127.0.0.1:1/");

    public static TheoryData<ConsulProfile> Profiles { get; } =
    [ConsulProfiles.Cluster, ConsulProfiles.SingleServer];

    private static PrimitiveSupport SupportOf(ConsulProfile profile, Primitive primitive)
    {
        var declared = ConsulProvider.Declare(profile);

        return Assert.Single(declared, support => support.Primitive == primitive);
    }

    private static ConsulProvider CreateProvider(
        Uri address,
        ConsulProfile? profile = null,
        ConsulTransport? transport = null,
        TimeSpan? sweepInterval = null,
        ConsulHostServices? host = null
    )
    {
        var effectiveTransport = transport ?? ConsulTransport.Create();
        var settings = new ConsulSettings(address, KeyPrefix)
        {
            SweepInterval = sweepInterval ?? ConsulSettings.DefaultSweepInterval,
        };

        return new ConsulProvider(
            effectiveTransport,
            profile ?? ConsulProfiles.Cluster,
            settings,
            host ?? ConsulHostServices.Default
        );
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullTransport_Throws()
    {
        var settings = new ConsulSettings(ClosedAddress, KeyPrefix);
        var host = ConsulHostServices.Default;
        var profile = ConsulProfiles.Cluster;

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulProvider(null!, profile, settings, host)
        );

        Assert.Equal("transport", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullProfile_Throws()
    {
        using var transport = ConsulTransport.Create();
        var settings = new ConsulSettings(ClosedAddress, KeyPrefix);
        var host = ConsulHostServices.Default;

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulProvider(transport, null!, settings, host)
        );

        Assert.Equal("profile", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullSettings_Throws()
    {
        using var transport = ConsulTransport.Create();
        var host = ConsulHostServices.Default;
        var profile = ConsulProfiles.Cluster;

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulProvider(transport, profile, null!, host)
        );

        Assert.Equal("settings", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullHost_Throws()
    {
        using var transport = ConsulTransport.Create();
        var settings = new ConsulSettings(ClosedAddress, KeyPrefix);
        var profile = ConsulProfiles.Cluster;

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulProvider(transport, profile, settings, null!)
        );

        Assert.Equal("host", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullJitter_Throws()
    {
        using var transport = ConsulTransport.Create();
        var settings = new ConsulSettings(ClosedAddress, KeyPrefix);
        var host = ConsulHostServices.Default;
        var profile = ConsulProfiles.Cluster;

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulProvider(transport, profile, settings, host, null!)
        );

        Assert.Equal("jitter", exception.ParamName);
    }

    [Fact]
    public void Constructor_Jitter_TimesTheFirstSweepWithTheDelayItDraws()
    {
        var delay = TimeSpan.FromMilliseconds(1_234);
        var jitter = new FixedJitter(delay);
        var time = new RecordingTimeProvider();
        var host = new ConsulHostServices(NullLoggerFactory.Instance, time);
        var transport = ConsulTransport.Create();
        var settings = new ConsulSettings(ClosedAddress, KeyPrefix);
        var profile = ConsulProfiles.Cluster;
        using var provider = new ConsulProvider(transport, profile, settings, host, jitter);
        var sweeper = provider.Sweeper;
        Assert.NotNull(sweeper);

        sweeper.Start();

        var dueTime = Assert.Single(time.DueTimes);
        Assert.Equal(delay, dueTime);
        var ceiling = Assert.Single(jitter.Ceilings);
        Assert.Equal(ConsulSettings.DefaultSweepInterval, ceiling);
    }

    [Fact]
    public void Constructor_InfiniteSweepInterval_MakesNoSweeper()
    {
        using var provider = CreateProvider(ClosedAddress, sweepInterval: Timeout.InfiniteTimeSpan);

        Assert.Null(provider.Sweeper);
    }

    [Fact]
    public void Constructor_FiniteSweepInterval_MakesASweeper()
    {
        using var provider = CreateProvider(ClosedAddress);

        Assert.NotNull(provider.Sweeper);
    }

    [Fact]
    public void Constructor_Settings_GiveTheStoreTheirConflictAttempts()
    {
        var transport = ConsulTransport.Create();
        var settings = new ConsulSettings(ClosedAddress, KeyPrefix)
        {
            MaxConflictAttempts = ConsulScriptedServers.MaxAttempts,
        };
        var host = ConsulHostServices.Default;
        var profile = ConsulProfiles.Cluster;

        using var provider = new ConsulProvider(transport, profile, settings, host);

        Assert.Equal(ConsulScriptedServers.MaxAttempts, provider.Store.Conflicts.MaxAttempts);
    }

    [Fact]
    public void Constructor_Host_GivesTheStoreItsClock()
    {
        var time = new FakeTimeProvider();
        var host = new ConsulHostServices(NullLoggerFactory.Instance, time);

        using var provider = CreateProvider(ClosedAddress, host: host);

        Assert.Same(time, provider.Store.Time);
    }

    [Fact]
    public void Constructor_Always_GivesTheWatchesTheStore()
    {
        using var provider = CreateProvider(ClosedAddress);

        Assert.Same(provider.Store, provider.Watches.Store);
    }

    [Fact]
    public void Constructor_Always_GivesTheWatchesTheSystemClockForTheirPauses()
    {
        var time = new FakeTimeProvider();
        var host = new ConsulHostServices(NullLoggerFactory.Instance, time);

        using var provider = CreateProvider(ClosedAddress, host: host);

        Assert.Same(TimeProvider.System, provider.Watches.Pauses);
    }

    #endregion

    #region Declaration Property Tests

    [Fact]
    public void Declaration_Always_NamesTheProviderAndTheProfile()
    {
        using var provider = CreateProvider(ClosedAddress);

        Assert.Equal("consul", provider.Declaration.Provider);
        Assert.Equal(ConsulProfiles.Cluster.Name, provider.Declaration.Profile);
    }

    [Fact]
    public void Declaration_Always_DeclaresTransactionsAloneUnsupported()
    {
        using var provider = CreateProvider(ClosedAddress, ConsulProfiles.SingleServer);

        var unsupported = provider.Declaration.Primitives.Where(support => !support.IsSupported);

        var only = Assert.Single(unsupported);
        Assert.Equal(Primitives.Transaction, only.Primitive);
    }

    [Fact]
    public void Declaration_Always_DeclaresEveryPrimitiveInOrder()
    {
        using var provider = CreateProvider(ClosedAddress);

        var declared = provider.Declaration.Primitives.Select(support => support.Primitive);

        Assert.Equal<Primitive>(Primitives.All, declared);
    }

    #endregion

    #region Declare Tests

    [Fact]
    public void Declare_NullProfile_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => ConsulProvider.Declare(null!));

        Assert.Equal("profile", exception.ParamName);
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void Declare_Profile_DeclaresOccurrencesWithTheProfilesGuaranteesOnTheCallersClock(
        ConsulProfile profile
    )
    {
        var support = SupportOf(profile, Primitives.Occurrence);

        Guarantee[] expected = [profile.Consistency, profile.Durability, Guarantees.CallerClock];
        Assert.Equal<Guarantee>(expected, support.Guarantees);
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void Declare_Profile_DeclaresSetsWithTheProfilesGuaranteesOnTheCallersClock(
        ConsulProfile profile
    )
    {
        var support = SupportOf(profile, Primitives.Set);

        Guarantee[] expected = [profile.Consistency, profile.Durability, Guarantees.CallerClock];
        Assert.Equal<Guarantee>(expected, support.Guarantees);
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void Declare_Profile_DeclaresCountersAtomicAcrossPartitionsOnTheCallersClock(
        ConsulProfile profile
    )
    {
        var support = SupportOf(profile, Primitives.Counter);

        Guarantee[] expected =
        [
            profile.Consistency,
            profile.Durability,
            Guarantees.CallerClock,
            Guarantees.AtomicAcrossPartitions,
        ];
        Assert.Equal<Guarantee>(expected, support.Guarantees);
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void Declare_Profile_DeclaresSequencesWithTheProfilesGuaranteesAlone(
        ConsulProfile profile
    )
    {
        var support = SupportOf(profile, Primitives.Sequence);

        Guarantee[] expected = [profile.Consistency, profile.Durability];
        Assert.Equal<Guarantee>(expected, support.Guarantees);
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void Declare_Profile_DeclaresRecordsWithTheProfilesGuaranteesOnTheCallersClock(
        ConsulProfile profile
    )
    {
        var support = SupportOf(profile, Primitives.Record);

        Guarantee[] expected = [profile.Consistency, profile.Durability, Guarantees.CallerClock];
        Assert.Equal<Guarantee>(expected, support.Guarantees);
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void Declare_Profile_DeclaresSessionsWithTheProfilesGuaranteesOnConsulsClock(
        ConsulProfile profile
    )
    {
        var support = SupportOf(profile, Primitives.Session);

        Guarantee[] expected = [profile.Consistency, profile.Durability, Guarantees.ServerClock];
        Assert.Equal<Guarantee>(expected, support.Guarantees);
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void Declare_Profile_DeclaresLeasesWithTheProfilesGuaranteesOnTheCallersClock(
        ConsulProfile profile
    )
    {
        var support = SupportOf(profile, Primitives.Lease);

        Guarantee[] expected = [profile.Consistency, profile.Durability, Guarantees.CallerClock];
        Assert.Equal<Guarantee>(expected, support.Guarantees);
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void Declare_Profile_DeclaresSemaphoresWithTheProfilesGuaranteesOnTheCallersClock(
        ConsulProfile profile
    )
    {
        var support = SupportOf(profile, Primitives.Semaphore);

        Guarantee[] expected = [profile.Consistency, profile.Durability, Guarantees.CallerClock];
        Assert.Equal<Guarantee>(expected, support.Guarantees);
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void Declare_Profile_DeclaresClaimsWithTheProfilesGuaranteesOnTheCallersClock(
        ConsulProfile profile
    )
    {
        var support = SupportOf(profile, Primitives.Claim);

        Guarantee[] expected = [profile.Consistency, profile.Durability, Guarantees.CallerClock];
        Assert.Equal<Guarantee>(expected, support.Guarantees);
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void Declare_Profile_DeclaresElectionsWithTheProfilesGuaranteesOnTheCallersClock(
        ConsulProfile profile
    )
    {
        var support = SupportOf(profile, Primitives.Election);

        Guarantee[] expected = [profile.Consistency, profile.Durability, Guarantees.CallerClock];
        Assert.Equal<Guarantee>(expected, support.Guarantees);
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void Declare_Profile_DeclaresMembershipWithTheProfilesGuaranteesOnConsulsClock(
        ConsulProfile profile
    )
    {
        var support = SupportOf(profile, Primitives.Membership);

        Guarantee[] expected = [profile.Consistency, profile.Durability, Guarantees.ServerClock];
        Assert.Equal<Guarantee>(expected, support.Guarantees);
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void Declare_Profile_DeclaresRecordWatchesWithTheProfilesConsistencyAndGapDetection(
        ConsulProfile profile
    )
    {
        var support = SupportOf(profile, Primitives.RecordWatch);

        Guarantee[] expected = [profile.Consistency, Guarantees.AtMostOnceWithGapDetection];
        Assert.Equal<Guarantee>(expected, support.Guarantees);
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void Declare_Profile_DeclaresNotificationsWithGapDetectionAlone(ConsulProfile profile)
    {
        var support = SupportOf(profile, Primitives.Notification);

        Guarantee[] expected = [Guarantees.AtMostOnceWithGapDetection];
        Assert.Equal<Guarantee>(expected, support.Guarantees);
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void Declare_Profile_DeclaresTransactionsUnsupported(ConsulProfile profile)
    {
        var support = SupportOf(profile, Primitives.Transaction);

        Assert.False(support.IsSupported);
    }

    [Fact]
    public void Declare_Profile_GivesTheReasonConsulsTransactionsCannotServeThem()
    {
        const string expected =
            "Consul's transactions compare no values and have no else branch, so the Consul provider doesn't serve transactions of conditions and two branches of writes.";

        var support = SupportOf(ConsulProfiles.Cluster, Primitives.Transaction);

        Assert.Equal(expected, support.UnsupportedReason);
    }

    #endregion

    #region GetPrimitiveService Tests

    [Theory]
    [InlineData(typeof(IOccurrenceService))]
    [InlineData(typeof(ICounterService))]
    [InlineData(typeof(ISequenceService))]
    [InlineData(typeof(ISetService))]
    [InlineData(typeof(IRecordService))]
    [InlineData(typeof(ISessionService))]
    [InlineData(typeof(ILeaseService))]
    [InlineData(typeof(ISemaphoreService))]
    [InlineData(typeof(IClaimService))]
    [InlineData(typeof(IElectionService))]
    [InlineData(typeof(IMembershipService))]
    [InlineData(typeof(IRecordWatchService))]
    [InlineData(typeof(INotificationService))]
    public void GetPrimitiveService_ServedType_ImplementsIt(Type serviceType)
    {
        using var provider = CreateProvider(ClosedAddress);

        var service = provider.GetPrimitiveService(serviceType);

        Assert.NotNull(service);
        Assert.IsAssignableFrom(serviceType, service);
    }

    [Fact]
    public void GetPrimitiveService_UnservedType_IsNull()
    {
        using var provider = CreateProvider(ClosedAddress);

        var service = provider.GetPrimitiveService(typeof(ITransactionService));

        Assert.Null(service);
    }

    [Fact]
    public void GetPrimitiveService_NullServiceType_Throws()
    {
        using var provider = CreateProvider(ClosedAddress);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            provider.GetPrimitiveService(null!)
        );

        Assert.Equal("serviceType", exception.ParamName);
    }

    #endregion

    #region ProbeAsync Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task ProbeAsync_OnTheCluster_PassesAndStartsTheSweeper(string release)
    {
        var address = servers.Cluster(release).Address;
        var time = new CountingTimeProvider();
        var host = new ConsulHostServices(NullLoggerFactory.Instance, time);
        using var provider = CreateProvider(address, host: host);

        var exception = await Record.ExceptionAsync(() =>
            provider.ProbeAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Null(exception);
        Assert.Equal(1, time.Timers);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task ProbeAsync_OnTheClusterWithNoSweep_PassesAndStartsNoTimer(string release)
    {
        var address = servers.Cluster(release).Address;
        var time = new CountingTimeProvider();
        var host = new ConsulHostServices(NullLoggerFactory.Instance, time);
        using var provider = CreateProvider(
            address,
            sweepInterval: Timeout.InfiniteTimeSpan,
            host: host
        );

        var exception = await Record.ExceptionAsync(() =>
            provider.ProbeAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Null(exception);
        Assert.Equal(0, time.Timers);
    }

    [Fact]
    public async Task ProbeAsync_WhenTheConnectionIsRefused_IsUnavailable()
    {
        var handler = new RefusingHandler();
        var transport = ConsulTransport.Create(handler);
        using var provider = CreateProvider(ClosedAddress, transport: transport);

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
        var transport = ConsulTransport.Create();
        var provider = CreateProvider(ClosedAddress, transport: transport);

        provider.Dispose();

        Assert.Throws<ObjectDisposedException>(() => transport.Client.CancelPendingRequests());
    }

    [Fact]
    public void Dispose_HostClient_LeavesTheClientWorking()
    {
        using var client = new HttpClient();
        var transport = ConsulTransport.FromHostClient(client);
        var provider = CreateProvider(ClosedAddress, transport: transport);

        provider.Dispose();

        var exception = Record.Exception(client.CancelPendingRequests);
        Assert.Null(exception);
    }

    #endregion

    #region DisposeAsync Tests

    [Fact]
    public async Task DisposeAsync_OwnedClient_DisposesTheClient()
    {
        var transport = ConsulTransport.Create();
        var provider = CreateProvider(ClosedAddress, transport: transport);

        await provider.DisposeAsync();

        Assert.Throws<ObjectDisposedException>(() => transport.Client.CancelPendingRequests());
    }

    [Fact]
    public async Task DisposeAsync_HostClient_LeavesTheClientWorking()
    {
        using var client = new HttpClient();
        var transport = ConsulTransport.FromHostClient(client);
        var provider = CreateProvider(ClosedAddress, transport: transport);

        await provider.DisposeAsync();

        var exception = Record.Exception(client.CancelPendingRequests);
        Assert.Null(exception);
    }

    [Fact]
    public async Task DisposeAsync_NoSweeper_DisposesTheClient()
    {
        var transport = ConsulTransport.Create();
        var provider = CreateProvider(
            ClosedAddress,
            transport: transport,
            sweepInterval: Timeout.InfiniteTimeSpan
        );

        await provider.DisposeAsync();

        Assert.Throws<ObjectDisposedException>(() => transport.Client.CancelPendingRequests());
    }

    #endregion

    private sealed class FixedJitter(TimeSpan delay) : IConsulJitter
    {
        public List<TimeSpan> Ceilings { get; } = [];

        public TimeSpan Next(TimeSpan ceiling)
        {
            Ceilings.Add(ceiling);
            return delay;
        }
    }

    private sealed class RecordingTimeProvider : FakeTimeProvider
    {
        public List<TimeSpan> DueTimes { get; } = [];

        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period
        )
        {
            DueTimes.Add(dueTime);
            return base.CreateTimer(callback, state, dueTime, period);
        }
    }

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
