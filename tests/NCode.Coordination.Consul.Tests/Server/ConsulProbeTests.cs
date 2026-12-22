// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Wire;
using static NCode.Coordination.Consul.Tests.Servers.ConsulTestScope;

namespace NCode.Coordination.Consul.Server.Tests;

public sealed class ConsulProbeTests(ConsulServers servers) : IDisposable
{
    private static Uri ClosedAddress { get; } = new("http://127.0.0.1:1/");

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private sealed class FixedTokens(string token) : IConsulTokens
    {
        public string NextProbeToken() => token;

        public OwnerToken NextOwnerToken() => new(token);
    }

    private sealed class NoRequestHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The probe sent a request.");
    }

    private (ConsulServer Server, ConsulProbe Probe) CreateProbe(
        Uri address,
        ConsulProfile profile,
        string? token,
        ConsulTransport? transport = null,
        IConsulTokens? tokens = null
    )
    {
        var settings = new ConsulSettings(address, KeyPrefix) { Token = token };
        var owned = transport ?? ConsulTransport.Create();
        var server = new ConsulServer(owned, settings);
        var keys = new ConsulKeys(KeyPrefix);
        var source = tokens ?? new ConsulRandomTokens();
        var probe = new ConsulProbe(server, keys, profile, source);
        Scope.Own(owned);

        return (server, probe);
    }

    #region RunAsync Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task RunAsync_OnTheClusterWithoutATokenAndTheClusterProfile_LeavesNoProbeKey(
        string release
    )
    {
        var address = servers.Cluster(release).Address;
        // Other tests probe the same cluster at the same time, so the test counts only its own probe's key.
        const string token = "0123456789abcdef";
        var tokens = new FixedTokens(token);
        var (server, probe) = CreateProbe(address, ConsulProfiles.Cluster, null, tokens: tokens);
        var path = new ConsulKeys(KeyPrefix).ForProbe(token);
        var read = new ConsulRead { Recurse = true, Consistent = true };

        await probe.RunAsync(TestContext.Current.CancellationToken);
        var answer = await server.ReadAsync(path, read, TestContext.Current.CancellationToken);

        Assert.Empty(answer.Entries);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task RunAsync_OnTheSingleServerWithItsTokenAndTheSingleServerProfile_Passes(
        string release
    )
    {
        var address = servers.Single(release).Address;
        var (_, probe) = CreateProbe(address, ConsulProfiles.SingleServer, ConsulCluster.Token);

        var exception = await Record.ExceptionAsync(() =>
            probe.RunAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Null(exception);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task RunAsync_OnTheSingleServerWithTheClusterProfile_IsUnsupported(string release)
    {
        var address = servers.Single(release).Address;
        var (_, probe) = CreateProbe(address, ConsulProfiles.Cluster, ConsulCluster.Token);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            probe.RunAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task RunAsync_WithAWrongToken_IsAccessDenied(string release)
    {
        var address = servers.Single(release).Address;
        var wrong = Guid.NewGuid().ToString("D");
        var (_, probe) = CreateProbe(address, ConsulProfiles.SingleServer, wrong);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            probe.RunAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.AccessDenied, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task RunAsync_OnTheSingleServerWithoutAToken_IsAccessDenied(string release)
    {
        var address = servers.Single(release).Address;
        var (_, probe) = CreateProbe(address, ConsulProfiles.SingleServer, null);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            probe.RunAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.AccessDenied, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task RunAsync_WithAHostClientThatHasAShortTimeout_IsUnsupported()
    {
        var handler = new NoRequestHandler();
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        var transport = ConsulTransport.FromHostClient(client);
        var (_, probe) = CreateProbe(ClosedAddress, ConsulProfiles.Cluster, null, transport);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            probe.RunAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(ConsulProbe.ClientTimeoutMessage, exception.Message);
    }

    #endregion

    #region IsSupportedVersion Tests

    [Theory]
    [InlineData("2.0.0", true)]
    [InlineData("2.1.1+ent", true)]
    [InlineData("2.2.0-rc1", true)]
    [InlineData("3.0.0", true)]
    [InlineData("1.22.3", false)]
    [InlineData("2.0", false)]
    [InlineData("v2.1.1", false)]
    [InlineData(null, false)]
    public void IsSupportedVersion_ForAVersion_SaysWhetherItIsAtLeastTwoZeroZero(
        string? version,
        bool expected
    )
    {
        var supported = ConsulProbe.IsSupportedVersion(version);

        Assert.Equal(expected, supported);
    }

    #endregion

    #region CheckVersion Tests

    [Fact]
    public void CheckVersion_NullVersion_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => ConsulProbe.CheckVersion(null!));

        Assert.Equal("version", exception.ParamName);
    }

    [Fact]
    public void CheckVersion_ForASupportedRelease_Passes()
    {
        var version = new ConsulVersion { HumanVersion = "2.1.1" };

        var exception = Record.Exception(() => ConsulProbe.CheckVersion(version));

        Assert.Null(exception);
    }

    [Fact]
    public void CheckVersion_ForAnOldRelease_IsUnsupportedAndNamesIt()
    {
        var version = new ConsulVersion { HumanVersion = "1.22.3" };

        var exception = Assert.Throws<CoordinationException>(() =>
            ConsulProbe.CheckVersion(version)
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(
            "The Consul agent runs release '1.22.3', and the provider needs Consul 2.0.0 or later.",
            exception.Message
        );
    }

    #endregion

    #region CheckLeader Tests

    [Fact]
    public void CheckLeader_NullLeader_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => ConsulProbe.CheckLeader(null!));

        Assert.Equal("leader", exception.ParamName);
    }

    [Fact]
    public void CheckLeader_ForAnEmptyLeader_IsUnsupported()
    {
        var exception = Assert.Throws<CoordinationException>(() => ConsulProbe.CheckLeader(""));

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal("The Consul datacenter knows no leader.", exception.Message);
    }

    [Fact]
    public void CheckLeader_ForALeader_Passes()
    {
        var exception = Record.Exception(() => ConsulProbe.CheckLeader("10.0.0.1:8300"));

        Assert.Null(exception);
    }

    #endregion

    #region CheckPeers Tests

    [Fact]
    public void CheckPeers_NullProfile_Throws()
    {
        ImmutableArray<string> peers = ["10.0.0.1:8300"];

        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulProbe.CheckPeers(peers, null!)
        );

        Assert.Equal("profile", exception.ParamName);
    }

    [Fact]
    public void CheckPeers_DefaultPeersAndTheClusterProfile_IsUnsupportedAndCountsNone()
    {
        ImmutableArray<string> peers = default;

        var exception = Assert.Throws<CoordinationException>(() =>
            ConsulProbe.CheckPeers(peers, ConsulProfiles.Cluster)
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(
            "The Consul datacenter has 0 servers, and the profile 'consul-cluster' needs 3 or more.",
            exception.Message
        );
    }

    [Fact]
    public void CheckPeers_ForTwoPeersAndTheClusterProfile_IsUnsupportedAndCountsThem()
    {
        ImmutableArray<string> peers = ["10.0.0.1:8300", "10.0.0.2:8300"];

        var exception = Assert.Throws<CoordinationException>(() =>
            ConsulProbe.CheckPeers(peers, ConsulProfiles.Cluster)
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(
            "The Consul datacenter has 2 servers, and the profile 'consul-cluster' needs 3 or more.",
            exception.Message
        );
    }

    [Fact]
    public void CheckPeers_ForThreePeersAndTheClusterProfile_Passes()
    {
        ImmutableArray<string> peers = ["10.0.0.1:8300", "10.0.0.2:8300", "10.0.0.3:8300"];

        var exception = Record.Exception(() =>
            ConsulProbe.CheckPeers(peers, ConsulProfiles.Cluster)
        );

        Assert.Null(exception);
    }

    #endregion
}
