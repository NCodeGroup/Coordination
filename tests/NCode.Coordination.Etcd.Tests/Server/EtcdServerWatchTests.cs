// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdServerWatchTests(EtcdServers servers) : IDisposable
{
    private static Uri First { get; } = new("http://127.0.0.1:2379/");

    private static Uri Second { get; } = new("http://127.0.0.2:2379/");

    private static EtcdWatchCreateRequest Request { get; } =
        new() { Key = "k/"u8.ToArray(), StartRevision = 1 };

    private EtcdServiceSetup<EtcdServer> Setup { get; } = new(servers, (server, _, _) => server);

    private EtcdQueuedHandler Handler { get; } = new();

    private EtcdTestScope Scope { get; } = new();

    public void Dispose()
    {
        Scope.Dispose();
        Setup.Dispose();
    }

    private EtcdServer CreateServer(params Uri[] endpoints)
    {
        var client = new HttpClient(Handler) { Timeout = Timeout.InfiniteTimeSpan };
        var transport = EtcdTransport.FromHostClient(client);
        var settings = new EtcdSettings([.. endpoints], EtcdTestScope.KeyPrefix);
        var server = new EtcdServer(transport, settings, null);
        Scope.Own(server);
        Scope.Own(transport);
        Scope.Own(client);
        return server;
    }

    #region OpenWatchAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task OpenWatchAsync_FromThePutsRevision_StreamsItsCreationThenThePut(
        string release
    )
    {
        var (server, _) = Setup.Create(release);
        var cancellationToken = TestContext.Current.CancellationToken;
        var key = EtcdTestScope.NewKey("watch");
        var put = new EtcdPutRequest { Key = key, Value = [1] };
        var written = await server.PutAsync(put, cancellationToken);
        var revision = written.Header?.Revision ?? 0;
        var request = new EtcdWatchCreateRequest { Key = key, StartRevision = revision };

        using var connection = await server.OpenWatchAsync(request, cancellationToken);
        var created = await connection.ReadAsync(cancellationToken);
        var changed = await connection.ReadAsync(cancellationToken);

        Assert.True(created.Created);
        Assert.False(created.Canceled);
        var change = Assert.Single(changed.Events);
        Assert.False(change.IsDelete);
        Assert.Equal(revision, change.Kv?.ModRevision);
        Assert.Equal(key, change.Kv?.Key);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    public async Task OpenWatchAsync_AStreamOpenPastTheRequestTimeout_StaysOpen(string release)
    {
        var endpoints = servers.Cluster(release).Endpoints;
        var settings = new EtcdSettings(endpoints, EtcdTestScope.KeyPrefix);
        var shortSettings = settings with { RequestTimeout = TimeSpan.FromSeconds(1) };
        var transport = EtcdTransport.Create();
        var server = new EtcdServer(transport, settings, null);
        var watching = new EtcdServer(transport, shortSettings, null);
        Scope.Own(server);
        Scope.Own(watching);
        Scope.Own(transport);
        var cancellationToken = TestContext.Current.CancellationToken;
        var key = EtcdTestScope.NewKey("watch");
        var read = new EtcdRangeRequest { Key = key, CountOnly = true };
        var before = await server.RangeAsync(read, cancellationToken);
        var start = (before.Header?.Revision ?? 0) + 1;
        var request = new EtcdWatchCreateRequest { Key = key, StartRevision = start };

        using var connection = await watching.OpenWatchAsync(request, cancellationToken);
        var created = await connection.ReadAsync(cancellationToken);
        // The request's timeout runs on the system's clock, which no fake clock moves, so the test outlives it.
        var pastTheTimeout = shortSettings.RequestTimeout * 2;
        await Task.Delay(pastTheTimeout, cancellationToken);
        var put = new EtcdPutRequest { Key = key, Value = [1] };
        await server.PutAsync(put, cancellationToken);
        var changed = await connection.ReadAsync(cancellationToken);

        Assert.True(created.Created);
        Assert.Single(changed.Events);
    }

    [Fact]
    public async Task OpenWatchAsync_NullRequest_Throws()
    {
        var server = CreateServer(First);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await server.OpenWatchAsync(null!, TestContext.Current.CancellationToken)
        );

        Assert.Equal("request", exception.ParamName);
    }

    [Fact]
    public async Task OpenWatchAsync_PlainHttpToARemoteHost_ThrowsUnsupportedAndSendsNothing()
    {
        var remote = new Uri("http://etcd.invalid:2379/");
        var server = CreateServer(remote);

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await server.OpenWatchAsync(Request, TestContext.Current.CancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Empty(Handler.Uris);
    }

    [Fact]
    public async Task OpenWatchAsync_AStream_SendsTheCreationAndReadsTheStream()
    {
        var server = CreateServer(First, Second);
        Handler.AnswerLines("{\"result\":{\"header\":{\"revision\":\"4\"},\"created\":true}}");
        var cancellationToken = TestContext.Current.CancellationToken;

        using var connection = await server.OpenWatchAsync(Request, cancellationToken);
        var created = await connection.ReadAsync(cancellationToken);

        Assert.True(created.Created);
        Assert.Equal(0, connection.Endpoint);
        var uri = Assert.Single(Handler.Uris);
        Assert.Equal("http://127.0.0.1:2379/v3/watch", uri?.AbsoluteUri);
        var body = Assert.Single(Handler.Bodies);
        Assert.Equal("{\"create_request\":{\"key\":\"ay8=\",\"start_revision\":\"1\"}}", body);
    }

    [Fact]
    public async Task OpenWatchAsync_WhenTheConnectionIsRefused_IsUnavailableAndMovesToTheNextEndpoint()
    {
        var server = CreateServer(First, Second);
        Handler.Refuse();
        Handler.AnswerLines("{\"result\":{\"created\":true}}");
        var cancellationToken = TestContext.Current.CancellationToken;

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await server.OpenWatchAsync(Request, cancellationToken)
        );
        using var connection = await server.OpenWatchAsync(Request, cancellationToken);

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(1, connection.Endpoint);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, CoordinationErrorCodes.Unavailable, 1)]
    [InlineData(HttpStatusCode.Forbidden, CoordinationErrorCodes.AccessDenied, 0)]
    public async Task OpenWatchAsync_AStatusOtherThanOk_ThrowsItsFailure(
        HttpStatusCode status,
        string code,
        int endpoint
    )
    {
        var server = CreateServer(First, Second);
        Handler.Answer(status, "{\"code\":14,\"message\":\"refused\"}");
        Handler.AnswerLines("{\"result\":{\"created\":true}}");
        var cancellationToken = TestContext.Current.CancellationToken;

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await server.OpenWatchAsync(Request, cancellationToken)
        );
        using var connection = await server.OpenWatchAsync(Request, cancellationToken);

        Assert.Equal(code, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(endpoint, connection.Endpoint);
    }

    #endregion

    #region RangeAtAsync Tests

    [Fact]
    public async Task RangeAtAsync_AnEndpoint_SendsTheReadThere()
    {
        var server = CreateServer(First, Second);
        Handler.Answer(HttpStatusCode.OK, "{\"header\":{\"revision\":\"9\"},\"count\":\"2\"}");
        var request = new EtcdRangeRequest { Key = "k/"u8.ToArray(), CountOnly = true };

        var response = await server.RangeAtAsync(1, request, TestContext.Current.CancellationToken);

        Assert.Equal(2L, response.Count);
        var uri = Assert.Single(Handler.Uris);
        Assert.Equal("http://127.0.0.2:2379/v3/kv/range", uri?.AbsoluteUri);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    public async Task RangeAtAsync_NoSuchEndpoint_Throws(int endpoint)
    {
        var server = CreateServer(First, Second);
        var request = new EtcdRangeRequest { Key = "k/"u8.ToArray() };

        var exception = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await server.RangeAtAsync(endpoint, request, TestContext.Current.CancellationToken)
        );

        Assert.Equal("endpoint", exception.ParamName);
    }

    [Fact]
    public async Task RangeAtAsync_NullRequest_Throws()
    {
        var server = CreateServer(First);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await server.RangeAtAsync(0, null!, TestContext.Current.CancellationToken)
        );

        Assert.Equal("request", exception.ParamName);
    }

    #endregion
}
