// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Moq;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Wire;
using static NCode.Coordination.Etcd.Tests.Servers.EtcdTestScope;

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdProbeTests(EtcdServers servers) : IDisposable
{
    private static EtcdStatusResponse Status(
        string version = "3.7.4",
        ulong leader = 1,
        string[]? errors = null
    ) =>
        new()
        {
            Version = version,
            Leader = leader,
            Errors = errors ?? [],
        };

    private static EtcdMemberListResponse Members(params IEnumerable<bool> learners) =>
        new()
        {
            Members =
            [
                .. learners.Select(
                    (isLearner, index) =>
                        new EtcdMember { Id = (ulong)index + 1, IsLearner = isLearner }
                ),
            ],
        };

    private EtcdTestScope Scope { get; } = new();

    private static Uri ClosedEndpoint { get; } = new("http://127.0.0.1:1/");

    private MockRepository Mocks { get; } = new(MockBehavior.Strict);

    public void Dispose()
    {
        Scope.Dispose();

        Mocks.Verify();
    }

    private (EtcdServer Server, EtcdProbe Probe) CreateProbe(
        ImmutableArray<Uri> endpoints,
        EtcdProfile profile,
        EtcdCredentials? credentials,
        EtcdTransport? transport = null,
        TimeSpan? requestTimeout = null,
        IEtcdTokens? tokens = null
    )
    {
        var settings = new EtcdSettings(endpoints, KeyPrefix)
        {
            RequestTimeout = requestTimeout ?? EtcdSettings.DefaultRequestTimeout,
        };
        var owned = transport ?? EtcdTransport.Create();
        var server = new EtcdServer(owned, settings, credentials);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = new EtcdKeys(KeyPrefix);
        var source = tokens ?? new EtcdRandomTokens();
        var probe = new EtcdProbe(server, leases, keys, profile, source);
        Scope.Own(server);
        Scope.Own(owned);

        return (server, probe);
    }

    #region RunAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task RunAsync_OnTheClusterWithoutAUser_PassesAndLeavesNoProbeKey(string release)
    {
        var endpoints = servers.Cluster(release).Endpoints;
        // Other tests probe the same cluster at the same time, so the test counts only its own probe's key.
        var token = RandomNumberGenerator.GetHexString(16, lowercase: true);
        var tokens = Mocks.Create<IEtcdTokens>();
        tokens.Setup(x => x.NextProbeToken()).Returns(token).Verifiable();
        var (server, probe) = CreateProbe(
            endpoints,
            EtcdProfiles.Cluster,
            null,
            tokens: tokens.Object
        );
        var start = new EtcdKeys(KeyPrefix).ForProbe(token);
        var end = EtcdKeys.RangeEnd(start);
        var range = new EtcdRangeRequest
        {
            Key = start,
            RangeEnd = end,
            CountOnly = true,
        };

        await probe.RunAsync(TestContext.Current.CancellationToken);
        var response = await server.RangeAsync(range, TestContext.Current.CancellationToken);

        Assert.Equal(0, response.Count);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task RunAsync_OnTheSingleMemberWithItsUserAndTheSingleMemberProfile_Passes(
        string release
    )
    {
        var endpoints = servers.Single(release).Endpoints;
        var (_, probe) = CreateProbe(endpoints, EtcdProfiles.SingleMember, User);

        var exception = await Record.ExceptionAsync(() =>
            probe.RunAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Null(exception);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task RunAsync_OnTheSingleMemberWithTheClusterProfile_IsUnsupported(string release)
    {
        var endpoints = servers.Single(release).Endpoints;
        var (_, probe) = CreateProbe(endpoints, EtcdProfiles.Cluster, User);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            probe.RunAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task RunAsync_WithAWrongPassword_IsAccessDenied(string release)
    {
        var endpoints = servers.Single(release).Endpoints;
        var credentials = new EtcdCredentials(EtcdCluster.UserName, "not-the-password");
        var (_, probe) = CreateProbe(endpoints, EtcdProfiles.SingleMember, credentials);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            probe.RunAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.AccessDenied, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task RunAsync_OnTheSingleMemberWithoutAUser_IsAccessDeniedWithTheHint(
        string release
    )
    {
        var endpoints = servers.Single(release).Endpoints;
        var (_, probe) = CreateProbe(endpoints, EtcdProfiles.SingleMember, null);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            probe.RunAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.AccessDenied, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdProbe.UserRequiredMessage, exception.Message);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task RunAsync_WhenTwoMembersArePaused_IsUnsupportedOrUnavailable(string release)
    {
        var image = EtcdImages.Of(release);
        await using var cluster = await EtcdCluster.StartAsync(
            image,
            3,
            TestContext.Current.CancellationToken
        );
        ImmutableArray<Uri> endpoints = [cluster.Endpoints[0]];
        var timeout = TimeSpan.FromSeconds(3);
        var (_, probe) = CreateProbe(
            endpoints,
            EtcdProfiles.Cluster,
            null,
            requestTimeout: timeout
        );
        await cluster.PauseAsync(1, TestContext.Current.CancellationToken);
        await cluster.PauseAsync(2, TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            probe.RunAsync(TestContext.Current.CancellationToken).AsTask()
        );

        // The member left reads its status alone. Once its election timeout passes without word from the paused
        // members, it knows no leader, and the probe refuses it as unsupported; before that it still names the old
        // leader, and the member list, a linearizable read that needs a quorum, fails as unavailable, by etcd's
        // error or by the 3-second request timeout. Which comes first depends on etcd's timing, so either code
        // passes. Both come from reads, before the probe writes anything, so the outcome is known either way.
        var isExpected =
            exception.Code == CoordinationErrorCodes.Unsupported
            || exception.Code == CoordinationErrorCodes.Unavailable;
        Assert.True(isExpected, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task RunAsync_WithAHostClientThatHasATimeout_IsUnsupported()
    {
        using var client = new HttpClient();
        var transport = EtcdTransport.FromHostClient(client);
        ImmutableArray<Uri> endpoints = [ClosedEndpoint];
        var (_, probe) = CreateProbe(endpoints, EtcdProfiles.Cluster, null, transport);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            probe.RunAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdProbe.ClientTimeoutMessage, exception.Message);
    }

    [Fact]
    public async Task RunAsync_WithAProbeToken_WritesAndDeletesTheKeyItNames()
    {
        var tokens = Mocks.Create<IEtcdTokens>();
        tokens.Setup(x => x.NextProbeToken()).Returns("0123456789abcdef").Verifiable();
        Dictionary<string, string> answers = new(StringComparer.Ordinal)
        {
            ["/v3/maintenance/status"] = """{"version":"3.7.4","leader":"1"}""",
            ["/v3/cluster/member/list"] = """{"members":[{"ID":"1"}]}""",
            ["/v3/kv/put"] = "{}",
            ["/v3/kv/deleterange"] = "{}",
            ["/v3/lease/grant"] = """{"ID":"5","TTL":"2"}""",
            ["/v3/lease/revoke"] = "{}",
        };
        var handler = new AnsweringHandler(answers);
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var transport = EtcdTransport.FromHostClient(client);
        ImmutableArray<Uri> endpoints = [new Uri("http://127.0.0.1:2379/")];
        var (_, probe) = CreateProbe(
            endpoints,
            EtcdProfiles.SingleMember,
            null,
            transport,
            tokens: tokens.Object
        );
        var key = Convert.ToBase64String("ncode-coordination/_probe/0123456789abcdef/"u8);

        await probe.RunAsync(TestContext.Current.CancellationToken);

        var expectedPut = $$"""{"key":"{{key}}","value":"AQ=="}""";
        var expectedDelete = $$"""{"key":"{{key}}"}""";
        var put = handler.Bodies["/v3/kv/put"];
        var delete = handler.Bodies["/v3/kv/deleterange"];
        Assert.Equal(expectedPut, put);
        Assert.Equal(expectedDelete, delete);
    }

    #endregion

    #region IsSupportedVersion Tests

    [Theory]
    [InlineData("3.5.0", true)]
    [InlineData("3.7.4", true)]
    [InlineData("3.6.0-rc.1", true)]
    [InlineData("4.0.0", true)]
    [InlineData("3.4.30", false)]
    [InlineData("3.5", false)]
    [InlineData("v3.7.4", false)]
    [InlineData(null, false)]
    public void IsSupportedVersion_ForAVersion_SaysWhetherItIsAtLeastThreeFiveZero(
        string? version,
        bool expected
    )
    {
        var supported = EtcdProbe.IsSupportedVersion(version);

        Assert.Equal(expected, supported);
    }

    #endregion

    #region CheckStatus Tests

    [Fact]
    public void CheckStatus_ForAHealthyMember_Passes()
    {
        var status = Status();

        var exception = Record.Exception(() => EtcdProbe.CheckStatus(status));

        Assert.Null(exception);
    }

    [Fact]
    public void CheckStatus_ForAnOldRelease_IsUnsupportedAndNamesIt()
    {
        var status = Status(version: "3.4.30");

        var exception = Assert.Throws<CoordinationException>(() => EtcdProbe.CheckStatus(status));

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(
            "The etcd member runs release '3.4.30', and the provider needs etcd 3.5.0 or later.",
            exception.Message
        );
    }

    [Fact]
    public void CheckStatus_ForAMemberWithErrors_IsUnsupportedAndListsThem()
    {
        var status = Status(errors: ["no space", "corrupt"]);

        var exception = Assert.Throws<CoordinationException>(() => EtcdProbe.CheckStatus(status));

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Equal("The etcd member reports errors: no space; corrupt", exception.Message);
    }

    [Fact]
    public void CheckStatus_ForAMemberWithoutALeader_IsUnsupported()
    {
        var status = Status(leader: 0);

        var exception = Assert.Throws<CoordinationException>(() => EtcdProbe.CheckStatus(status));

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Equal("The etcd member knows no leader.", exception.Message);
    }

    [Fact]
    public void CheckStatus_NullStatus_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => EtcdProbe.CheckStatus(null!));

        Assert.Equal("status", exception.ParamName);
    }

    #endregion

    #region CheckMembers Tests

    [Fact]
    public void CheckMembers_ForThreeVotersAndTheClusterProfile_Passes()
    {
        var members = Members(false, false, false);

        var exception = Record.Exception(() =>
            EtcdProbe.CheckMembers(members, EtcdProfiles.Cluster)
        );

        Assert.Null(exception);
    }

    [Fact]
    public void CheckMembers_ForTwoVoters_IsUnsupportedWithTheCount()
    {
        var members = Members(false, false);

        var exception = Assert.Throws<CoordinationException>(() =>
            EtcdProbe.CheckMembers(members, EtcdProfiles.Cluster)
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(
            "The etcd cluster has 2 voting members, and the profile 'etcd-cluster' needs 3 or more.",
            exception.Message
        );
    }

    [Fact]
    public void CheckMembers_ForTwoVotersAndALearner_IsUnsupportedWithTheCount()
    {
        var members = Members(false, false, true);

        var exception = Assert.Throws<CoordinationException>(() =>
            EtcdProbe.CheckMembers(members, EtcdProfiles.Cluster)
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Equal(
            "The etcd cluster has 2 voting members, and the profile 'etcd-cluster' needs 3 or more.",
            exception.Message
        );
    }

    [Fact]
    public void CheckMembers_NullMembers_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            EtcdProbe.CheckMembers(null!, EtcdProfiles.Cluster)
        );

        Assert.Equal("members", exception.ParamName);
    }

    [Fact]
    public void CheckMembers_NullProfile_Throws()
    {
        var members = Members(false, false, false);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            EtcdProbe.CheckMembers(members, null!)
        );

        Assert.Equal("profile", exception.ParamName);
    }

    #endregion

    #region ClientTimeoutMessage Property Tests

    [Fact]
    public void ClientTimeoutMessage_Always_SaysWhyTheTimeoutMustBeInfinite()
    {
        Assert.Equal(
            "The host's HttpClient for the etcd provider must have an infinite Timeout, since the provider sets how long each of its requests may take: set HttpClient.Timeout to Timeout.InfiniteTimeSpan.",
            EtcdProbe.ClientTimeoutMessage
        );
    }

    #endregion

    /// <summary>
    /// Answers each request with 200 and the JSON that the test gives for the request's path, and records each
    /// request's body under its path.
    /// </summary>
    private sealed class AnsweringHandler(IReadOnlyDictionary<string, string> answers)
        : HttpMessageHandler
    {
        private static UTF8Encoding StrictUtf8 { get; } = new(false, true);

        private Dictionary<string, string> Answers { get; } = new(answers, StringComparer.Ordinal);

        public Dictionary<string, string> Bodies { get; } = new(StringComparer.Ordinal);

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            var uri = request.RequestUri
                ?? throw new InvalidOperationException("The request has no URI.");
            var path = uri.AbsolutePath;
            if (!Answers.TryGetValue(path, out var answer))
            {
                throw new InvalidOperationException($"The test gives no answer for {path}.");
            }

            var body = request.Content is { } content
                ? await content.ReadAsStringAsync(cancellationToken)
                : string.Empty;
            Bodies.Add(path, body);

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(answer, StrictUtf8, "application/json"),
            };
        }
    }
}
