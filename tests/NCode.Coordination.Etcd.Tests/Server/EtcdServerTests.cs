// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text.Json;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdServerTests : IDisposable
{
    private static Uri First { get; } = new("http://127.0.0.1:2379/");

    private static Uri Second { get; } = new("http://127.0.0.2:2379/");

    private static EtcdSettings DefaultSettings { get; } =
        new([First, Second], "ncode-coordination/");

    private StubHandler Handler { get; } = new();

    private List<IDisposable> Disposables { get; } = [];

    public void Dispose()
    {
        foreach (var disposable in Disposables)
        {
            disposable.Dispose();
        }
    }

    private static EtcdRangeRequest RangeRequest() => new() { Key = "k/"u8.ToArray() };

    private static EtcdPutRequest PutRequest() =>
        new() { Key = "k/"u8.ToArray(), Value = "v"u8.ToArray() };

    private static Func<CancellationToken, Task<HttpResponseMessage>> Respond(
        HttpStatusCode status,
        string json
    ) =>
        _ => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(json) });

    private static Func<CancellationToken, Task<HttpResponseMessage>> Fault(Exception exception) =>
        _ => Task.FromException<HttpResponseMessage>(exception);

    private EtcdServer CreateServer(
        EtcdSettings? settings = null,
        EtcdCredentials? credentials = null
    )
    {
        var client = new HttpClient(Handler) { Timeout = Timeout.InfiniteTimeSpan };
        var transport = EtcdTransport.FromHostClient(client);
        var server = new EtcdServer(transport, settings ?? DefaultSettings, credentials);
        Disposables.Add(server);
        Disposables.Add(transport);
        Disposables.Add(client);
        return server;
    }

    #region RangeAsync Tests

    [Fact]
    public async Task RangeAsync_RemoteHttpEndpoint_ThrowsUnsupportedAndSendsNothing()
    {
        var settings = new EtcdSettings([new Uri("http://etcd.example.com:2379/")], "p/");
        var server = CreateServer(settings);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(RangeRequest(), TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdEndpoints.UnencryptedMessage, exception.Message);
        Assert.Empty(Handler.Uris);
    }

    [Fact]
    public async Task RangeAsync_RemoteHttpEndpointAllowed_Sends()
    {
        var settings = new EtcdSettings([new Uri("http://etcd.example.com:2379/")], "p/")
        {
            AllowUnencryptedConnections = true,
        };
        var server = CreateServer(settings);
        Handler.Answers.Enqueue(Respond(HttpStatusCode.OK, "{}"));

        await server.RangeAsync(RangeRequest(), TestContext.Current.CancellationToken);

        Assert.Single(Handler.Uris);
    }

    [Fact]
    public async Task RangeAsync_RequestOverMaxRequestBytes_ThrowsLimitExceededAndSendsNothing()
    {
        var server = CreateServer(DefaultSettings with { MaxRequestBytes = 1 });

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(RangeRequest(), TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Contains("carries 2 bytes", exception.Message);
        Assert.Contains("more than the 1 that", exception.Message);
        Assert.Empty(Handler.Uris);
    }

    [Fact]
    public async Task RangeAsync_RequestAtMaxRequestBytes_Sends()
    {
        var server = CreateServer(DefaultSettings with { MaxRequestBytes = 2 });
        Handler.Answers.Enqueue(Respond(HttpStatusCode.OK, "{}"));

        await server.RangeAsync(RangeRequest(), TestContext.Current.CancellationToken);

        Assert.Single(Handler.Uris);
    }

    [Fact]
    public async Task RangeAsync_Request_PostsJsonToTheEndpoint()
    {
        var server = CreateServer();
        Handler.Answers.Enqueue(Respond(HttpStatusCode.OK, "{}"));

        await server.RangeAsync(RangeRequest(), TestContext.Current.CancellationToken);

        Assert.Equal(new Uri("http://127.0.0.1:2379/v3/kv/range"), Assert.Single(Handler.Uris));
        Assert.Equal("""{"key":"ay8="}""", Assert.Single(Handler.Bodies));
        Assert.Equal("application/json", Assert.Single(Handler.ContentTypes));
        Assert.Null(Assert.Single(Handler.Authorizations));
    }

    [Fact]
    public async Task RangeAsync_ConnectionError_IsKnownUnavailableAndMovesToTheNextEndpoint()
    {
        var server = CreateServer();
        Handler.Answers.Enqueue(
            Fault(new HttpRequestException(HttpRequestError.ConnectionError, "refused"))
        );

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(RangeRequest(), TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(Second, server.CurrentEndpoint);
    }

    [Fact]
    public async Task RangeAsync_ResponseEnded_IsKnown()
    {
        var server = CreateServer();
        Handler.Answers.Enqueue(
            Fault(new HttpRequestException(HttpRequestError.ResponseEnded, "ended"))
        );

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(RangeRequest(), TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task RangeAsync_ServiceUnavailable_IsKnown()
    {
        var server = CreateServer();
        Handler.Answers.Enqueue(Respond(HttpStatusCode.ServiceUnavailable, "{}"));

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(RangeRequest(), TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task RangeAsync_WithUser_AuthenticatesFirst()
    {
        var server = CreateServer(credentials: new EtcdCredentials("u", "p"));
        Handler.Answers.Enqueue(Respond(HttpStatusCode.OK, """{"token":"t1"}"""));
        Handler.Answers.Enqueue(Respond(HttpStatusCode.OK, "{}"));

        await server.RangeAsync(RangeRequest(), TestContext.Current.CancellationToken);

        Assert.Equal(new Uri("http://127.0.0.1:2379/v3/auth/authenticate"), Handler.Uris[0]);
        Assert.Equal("""{"name":"u","password":"p"}""", Handler.Bodies[0]);
        Assert.Null(Handler.Authorizations[0]);
        Assert.Equal(new Uri("http://127.0.0.1:2379/v3/kv/range"), Handler.Uris[1]);
        Assert.Equal("t1", Handler.Authorizations[1]);
    }

    [Fact]
    public async Task RangeAsync_WithUserAfterTheFirst_SendsTheKeptToken()
    {
        var server = CreateServer(credentials: new EtcdCredentials("u", "p"));
        Handler.Answers.Enqueue(Respond(HttpStatusCode.OK, """{"token":"t1"}"""));
        Handler.Answers.Enqueue(Respond(HttpStatusCode.OK, "{}"));
        Handler.Answers.Enqueue(Respond(HttpStatusCode.OK, "{}"));

        await server.RangeAsync(RangeRequest(), TestContext.Current.CancellationToken);
        await server.RangeAsync(RangeRequest(), TestContext.Current.CancellationToken);

        Assert.Equal(3, Handler.Uris.Count);
        Assert.Equal("t1", Handler.Authorizations[2]);
    }

    [Fact]
    public async Task RangeAsync_WithUserAndUnauthorized_RenewsTheTokenAndSendsAgain()
    {
        var server = CreateServer(credentials: new EtcdCredentials("u", "p"));
        Handler.Answers.Enqueue(Respond(HttpStatusCode.OK, """{"token":"t1"}"""));
        Handler.Answers.Enqueue(Respond(HttpStatusCode.Unauthorized, """{"code":16}"""));
        Handler.Answers.Enqueue(Respond(HttpStatusCode.OK, """{"token":"t2"}"""));
        Handler.Answers.Enqueue(Respond(HttpStatusCode.OK, "{}"));

        await server.RangeAsync(RangeRequest(), TestContext.Current.CancellationToken);

        Assert.Equal<string?>([null, "t1", null, "t2"], Handler.Authorizations);
        Assert.Equal(First, server.CurrentEndpoint);
    }

    [Fact]
    public async Task RangeAsync_WithUserAndTwoUnauthorized_IsAccessDenied()
    {
        var server = CreateServer(credentials: new EtcdCredentials("u", "p"));
        Handler.Answers.Enqueue(Respond(HttpStatusCode.OK, """{"token":"t1"}"""));
        Handler.Answers.Enqueue(Respond(HttpStatusCode.Unauthorized, """{"code":16}"""));
        Handler.Answers.Enqueue(Respond(HttpStatusCode.OK, """{"token":"t2"}"""));
        Handler.Answers.Enqueue(Respond(HttpStatusCode.Unauthorized, """{"code":16}"""));

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(RangeRequest(), TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.AccessDenied, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(4, Handler.Uris.Count);
    }

    [Fact]
    public async Task RangeAsync_WithoutUserAndUnauthorized_IsAccessDeniedWithoutRenewing()
    {
        var server = CreateServer();
        Handler.Answers.Enqueue(Respond(HttpStatusCode.Unauthorized, """{"code":16}"""));

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(RangeRequest(), TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.AccessDenied, exception.Code);
        Assert.Single(Handler.Uris);
    }

    [Fact]
    public async Task RangeAsync_WithUserAndAnotherRequestRenewedTheToken_SendsTheNewTokenWithoutAuthenticating()
    {
        var server = CreateServer(credentials: new EtcdCredentials("u", "p"));
        server.UseToken("t1");
        Handler.Answers.Enqueue(cancellationToken =>
        {
            server.UseToken("t2");
            return Respond(HttpStatusCode.Unauthorized, """{"code":16}""")(cancellationToken);
        });
        Handler.Answers.Enqueue(Respond(HttpStatusCode.OK, "{}"));

        await server.RangeAsync(RangeRequest(), TestContext.Current.CancellationToken);

        Assert.Equal<string?>(["t1", "t2"], Handler.Authorizations);
        Assert.All(Handler.Uris, uri => Assert.EndsWith("/v3/kv/range", uri.AbsolutePath));
    }

    [Fact]
    public async Task RangeAsync_RemoteHttpEndpointWithUser_ThrowsUnsupportedAndSendsNothing()
    {
        var settings = new EtcdSettings([new Uri("http://etcd.example.com:2379/")], "p/");
        var credentials = new EtcdCredentials("u", "secret-password");
        var server = CreateServer(settings, credentials);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(RangeRequest(), TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdEndpoints.UnencryptedMessage, exception.Message);
        Assert.Empty(Handler.Uris);
    }

    #endregion

    #region PutAsync Tests

    [Fact]
    public async Task PutAsync_ResponseEnded_IsUnknown()
    {
        var server = CreateServer();
        Handler.Answers.Enqueue(
            Fault(new HttpRequestException(HttpRequestError.ResponseEnded, "ended"))
        );

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(PutRequest(), TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task PutAsync_Timeout_IsUnknownWithACancellationInner()
    {
        var server = CreateServer(
            DefaultSettings with
            {
                RequestTimeout = TimeSpan.FromMilliseconds(50),
            }
        );
        Handler.Answers.Enqueue(async cancellationToken =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(PutRequest(), TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
        Assert.IsAssignableFrom<OperationCanceledException>(exception.InnerException);
    }

    [Fact]
    public async Task PutAsync_CallerCancellation_ThrowsOperationCanceled()
    {
        var server = CreateServer();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        Handler.Answers.Enqueue(async cancellationToken =>
        {
            await source.CancelAsync();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            server.PutAsync(PutRequest(), source.Token).AsTask()
        );
    }

    [Theory]
    [InlineData(503, CoordinationErrorCodes.Unavailable, true, true)]
    [InlineData(504, CoordinationErrorCodes.Unavailable, true, true)]
    [InlineData(429, CoordinationErrorCodes.Unavailable, false, true)]
    [InlineData(400, CoordinationErrorCodes.LimitExceeded, false, false)]
    [InlineData(403, CoordinationErrorCodes.AccessDenied, false, false)]
    public async Task PutAsync_Status_IsClassified(
        int status,
        string code,
        bool outcomeUnknown,
        bool moves
    )
    {
        var server = CreateServer();
        Handler.Answers.Enqueue(
            Respond((HttpStatusCode)status, """{"code":14,"message":"no leader"}""")
        );

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(PutRequest(), TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(code, exception.Code);
        Assert.Equal(outcomeUnknown, exception.OutcomeUnknown);
        Assert.Contains("no leader", exception.Message);
        Assert.Equal(moves ? Second : First, server.CurrentEndpoint);
    }

    [Fact]
    public async Task PutAsync_NotFound_ThrowsLeaseNotFoundAndStays()
    {
        var server = CreateServer();
        Handler.Answers.Enqueue(
            Respond(HttpStatusCode.NotFound, """{"code":5,"message":"lease not found"}""")
        );

        var exception = await Assert.ThrowsAsync<EtcdLeaseNotFoundException>(() =>
            server.PutAsync(PutRequest(), TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Contains("lease not found", exception.Message);
        Assert.Equal(First, server.CurrentEndpoint);
    }

    [Fact]
    public async Task PutAsync_OkWithAnUnparsableBody_IsUnknown()
    {
        var server = CreateServer();
        Handler.Answers.Enqueue(Respond(HttpStatusCode.OK, "<html>"));

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(PutRequest(), TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
        Assert.IsType<JsonException>(exception.InnerException);
    }

    #endregion

    #region AuthenticateAsync Tests

    [Fact]
    public async Task AuthenticateAsync_BadRequest_IsAccessDeniedWithoutThePassword()
    {
        var server = CreateServer(credentials: new EtcdCredentials("u", "secret-password"));
        Handler.Answers.Enqueue(
            Respond(HttpStatusCode.BadRequest, """{"code":3,"message":"invalid auth"}""")
        );

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.AuthenticateAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.AccessDenied, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.StartsWith(EtcdServer.AuthenticationRefusedPrefix, exception.Message);
        Assert.Contains("invalid auth", exception.Message);
        Assert.DoesNotContain("secret-password", exception.Message);
    }

    [Fact]
    public async Task AuthenticateAsync_OkWithoutAToken_IsKnownUnavailable()
    {
        var server = CreateServer(credentials: new EtcdCredentials("u", "p"));
        Handler.Answers.Enqueue(Respond(HttpStatusCode.OK, "{}"));

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.AuthenticateAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task AuthenticateAsync_RemoteHttpEndpointWithUser_ThrowsUnsupportedAndSendsNothing()
    {
        var settings = new EtcdSettings([new Uri("http://etcd.example.com:2379/")], "p/");
        var credentials = new EtcdCredentials("u", "secret-password");
        var server = CreateServer(settings, credentials);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.AuthenticateAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdEndpoints.UnencryptedMessage, exception.Message);
        Assert.Empty(Handler.Uris);
    }

    [Fact]
    public async Task AuthenticateAsync_RemoteHttpEndpointAllowed_PostsToTheAuthenticatePath()
    {
        var settings = new EtcdSettings([new Uri("http://etcd.example.com:2379/")], "p/")
        {
            AllowUnencryptedConnections = true,
        };
        var credentials = new EtcdCredentials("u", "secret-password");
        var server = CreateServer(settings, credentials);
        Handler.Answers.Enqueue(Respond(HttpStatusCode.OK, """{"token":"t1"}"""));

        await server.AuthenticateAsync(TestContext.Current.CancellationToken);

        var uri = Assert.Single(Handler.Uris);
        Assert.Equal(new Uri("http://etcd.example.com:2379/v3/auth/authenticate"), uri);
    }

    #endregion

    #region LeaseKeepAliveAsync Tests

    [Fact]
    public async Task LeaseKeepAliveAsync_EmptyAnswer_IsUnknown()
    {
        var server = CreateServer();
        Handler.Answers.Enqueue(Respond(HttpStatusCode.OK, "{}"));

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.LeaseKeepAliveAsync(7, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
    }

    #endregion

    private sealed class StubHandler : HttpMessageHandler
    {
        public Queue<Func<CancellationToken, Task<HttpResponseMessage>>> Answers { get; } = [];

        public List<Uri> Uris { get; } = [];

        public List<string> Bodies { get; } = [];

        public List<string?> ContentTypes { get; } = [];

        public List<string?> Authorizations { get; } = [];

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
            ContentTypes.Add(request.Content?.Headers.ContentType?.ToString());
            Authorizations.Add(
                request.Headers.TryGetValues("Authorization", out var values)
                    ? Assert.Single(values)
                    : null
            );

            if (!Answers.TryDequeue(out var answer))
            {
                throw new InvalidOperationException("The test queued no answer for this request.");
            }

            return await answer(cancellationToken);
        }
    }
}
