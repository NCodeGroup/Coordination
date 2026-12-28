// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using NCode.Coordination.Consul.Server;
using static NCode.Coordination.Consul.Tests.Servers.ConsulTestScope;

namespace NCode.Coordination.Consul.Tests.Servers;

public sealed class ConsulClusterTests : IDisposable
{
    private const int ServerCount = 3;

    private const int SingleServerCount = 1;

    private const int OnlyServer = 0;

    private const int FirstServer = 0;

    private const int SecondServer = 1;

    private const int ThirdServer = 2;

    private const string FirstAddress = "172.18.0.2:8300";

    private const string SecondAddress = "172.18.0.3:8300";

    private const string ThirdAddress = "172.18.0.4:8300";

    private const string OutsideAddress = "172.18.0.9:8300";

    private const string AutopilotPath = "v1/operator/autopilot/configuration";

    private const string CleanupProperty = "CleanupDeadServers";

    private const string AgentSelfPath = "v1/agent/self";

    private const string DebugConfigProperty = "DebugConfig";

    private const string HandshakeTimeoutProperty = "RPCHandshakeTimeout";

    private const string NoHandshakeTimeout = "0s";

    private const string DefaultHandshakeTimeout = "5s";

    private const string EveryServersNode = """[{"Node":"c0"},{"Node":"c1"},{"Node":"c2"}]""";

    private const string SecondServersNodeMissing = """[{"Node":"c0"},{"Node":"c2"}]""";

    private const string NoNode = "[]";

    private const string NoArray = "null";

    private const string NodeWithoutAName =
        """[{"ID":"40e4a748-2192-161a-0510-9bf59fe950b5"},{"Node":"c0"}]""";

    private const string NodeNamedByANumber = """[{"Node":0}]""";

    private static IReadOnlyList<string> Own { get; } = [FirstAddress, SecondAddress, ThirdAddress];

    private static Uri Unreachable { get; } = new("http://127.0.0.1:1/");

    private static ReadOnlyMemory<byte> Value { get; } = "v"u8.ToArray();

    private static async ValueTask<string?> ReadRpcHandshakeTimeoutAsync(
        string release,
        CancellationToken cancellationToken
    )
    {
        var image = ConsulImages.Of(release);
        await using var cluster = await ConsulCluster.StartAsync(
            image,
            SingleServerCount,
            cancellationToken
        );
        using var client = new HttpClient();
        var requestUri = new Uri(cluster.Address, AgentSelfPath);

        var body = await client.GetStringAsync(requestUri, cancellationToken);
        var agent = JsonSerializer.Deserialize<JsonElement>(body);
        var debug = agent.GetProperty(DebugConfigProperty);

        return debug.GetProperty(HandshakeTimeoutProperty).GetString();
    }

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private ConsulServer CreateServer(Uri address)
    {
        var settings = new ConsulSettings(address, KeyPrefix);
        var transport = ConsulTransport.Create();
        Scope.Own(transport);

        return new ConsulServer(transport, settings);
    }

    #region AgreedLeader Tests

    [Fact]
    public void AgreedLeader_WhenEveryServerNamesTheSameServer_ReturnsThatServer()
    {
        string?[] named = [SecondAddress, SecondAddress, SecondAddress];

        var leader = ConsulCluster.AgreedLeader(named, Own, ConsulCluster.NoServer);

        Assert.Equal(SecondServer, leader);
    }

    [Fact]
    public void AgreedLeader_WhenAServerDidNotAnswer_ReturnsNoServer()
    {
        string?[] named = [SecondAddress, null, SecondAddress];

        var leader = ConsulCluster.AgreedLeader(named, Own, ConsulCluster.NoServer);

        Assert.Equal(ConsulCluster.NoServer, leader);
    }

    [Fact]
    public void AgreedLeader_WhenAServerNamesNoLeader_ReturnsNoServer()
    {
        string?[] named = [SecondAddress, string.Empty, SecondAddress];

        var leader = ConsulCluster.AgreedLeader(named, Own, ConsulCluster.NoServer);

        Assert.Equal(ConsulCluster.NoServer, leader);
    }

    [Fact]
    public void AgreedLeader_WhenTheServersDisagree_ReturnsNoServer()
    {
        string?[] named = [SecondAddress, ThirdAddress, SecondAddress];

        var leader = ConsulCluster.AgreedLeader(named, Own, ConsulCluster.NoServer);

        Assert.Equal(ConsulCluster.NoServer, leader);
    }

    [Fact]
    public void AgreedLeader_WhenTheLeaderIsNoneOfTheServers_ReturnsNoServer()
    {
        string?[] named = [OutsideAddress, OutsideAddress, OutsideAddress];

        var leader = ConsulCluster.AgreedLeader(named, Own, ConsulCluster.NoServer);

        Assert.Equal(ConsulCluster.NoServer, leader);
    }

    [Fact]
    public void AgreedLeader_WhenOnlyTheExcludedServerDisagrees_ReturnsTheOthersLeader()
    {
        string?[] named = [FirstAddress, ThirdAddress, ThirdAddress];

        var leader = ConsulCluster.AgreedLeader(named, Own, FirstServer);

        Assert.Equal(ThirdServer, leader);
    }

    #endregion

    #region NamesEveryServer Tests

    [Fact]
    public void NamesEveryServer_WhenTheCatalogNamesEachServersNode_ReturnsTrue()
    {
        var named = ConsulCluster.NamesEveryServer(EveryServersNode, ServerCount);

        Assert.True(named);
    }

    [Fact]
    public void NamesEveryServer_WhenAServersNodeIsMissing_ReturnsFalse()
    {
        var named = ConsulCluster.NamesEveryServer(SecondServersNodeMissing, ServerCount);

        Assert.False(named);
    }

    [Fact]
    public void NamesEveryServer_WhenTheCatalogHoldsNoNode_ReturnsFalse()
    {
        var named = ConsulCluster.NamesEveryServer(NoNode, SingleServerCount);

        Assert.False(named);
    }

    [Fact]
    public void NamesEveryServer_WhenTheBodyIsNoArray_ReturnsFalse()
    {
        var named = ConsulCluster.NamesEveryServer(NoArray, SingleServerCount);

        Assert.False(named);
    }

    [Fact]
    public void NamesEveryServer_WhenANodeHasNoName_ReadsTheOthers()
    {
        var named = ConsulCluster.NamesEveryServer(NodeWithoutAName, SingleServerCount);

        Assert.True(named);
    }

    [Fact]
    public void NamesEveryServer_WhenANodesNameIsNoString_ReturnsFalse()
    {
        var named = ConsulCluster.NamesEveryServer(NodeNamedByANumber, SingleServerCount);

        Assert.False(named);
    }

    #endregion

    #region ReadLeaderAsync Tests

    [Fact]
    public async Task ReadLeaderAsync_WhenTheServerDoesNotAnswer_ReturnsNull()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var named = await ConsulCluster.ReadLeaderAsync(Unreachable, cancellationToken);

        Assert.Null(named);
    }

    #endregion

    #region WaitForLeaderAsync Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task WaitForLeaderAsync_WhenTheLeaderIsPaused_ReturnsAnotherServer(string release)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var image = ConsulImages.Of(release);
        await using var cluster = await ConsulCluster.StartAsync(
            image,
            ServerCount,
            cancellationToken
        );
        var leader = await cluster.WaitForLeaderAsync(ConsulCluster.NoServer, cancellationToken);

        await cluster.PauseAsync(leader, cancellationToken);
        var next = await FaultSupport.RunThenRepairAsync(
            token => cluster.WaitForLeaderAsync(leader, token),
            token => cluster.UnpauseAsync(leader, token),
            cancellationToken
        );

        Assert.NotEqual(leader, next);
        Assert.InRange(next, 0, ServerCount - 1);
    }

    #endregion

    #region StartAsync Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task StartAsync_WithThreeServers_TurnsOffTheCleanupOfDeadServers(string release)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var image = ConsulImages.Of(release);
        await using var cluster = await ConsulCluster.StartAsync(
            image,
            ServerCount,
            cancellationToken
        );
        using var client = new HttpClient();
        var requestUri = new Uri(cluster.Address, AutopilotPath);

        var body = await client.GetStringAsync(requestUri, cancellationToken);
        var configuration = JsonSerializer.Deserialize<JsonElement>(body);
        var cleanup = configuration.GetProperty(CleanupProperty).GetBoolean();

        Assert.False(cleanup);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release20)]
    public async Task StartAsync_OnRelease20_TurnsOffTheRpcHandshakeTimeout(string release)
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var timeout = await ReadRpcHandshakeTimeoutAsync(release, cancellationToken);

        Assert.Equal(NoHandshakeTimeout, timeout);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    public async Task StartAsync_OnRelease21_KeepsTheDefaultRpcHandshakeTimeout(string release)
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var timeout = await ReadRpcHandshakeTimeoutAsync(release, cancellationToken);

        Assert.Equal(DefaultHandshakeTimeout, timeout);
    }

    #endregion

    #region StartAgainAsync Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task StartAgainAsync_AfterAStopOnDisk_KeepsTheServersData(string release)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var image = ConsulImages.Of(release);
        await using var cluster = await ConsulCluster.StartOnDiskAsync(
            image,
            SingleServerCount,
            cancellationToken
        );
        var key = NewKey("restart");
        var before = CreateServer(cluster.Address);
        _ = await before.PutAsync(key, Value, cancellationToken);

        await cluster.StopAsync(OnlyServer, cancellationToken);
        await cluster.StartAgainAsync(OnlyServer, cancellationToken);
        var after = CreateServer(cluster.Address);
        var read = new ConsulRead { Consistent = true };
        var found = await after.ReadAsync(key, read, cancellationToken);

        var entry = Assert.Single(found.Entries);
        Assert.Equal(key, entry.Key);
    }

    #endregion
}
