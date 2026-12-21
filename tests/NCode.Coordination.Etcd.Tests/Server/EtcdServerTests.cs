// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdServerTests : IDisposable
{
    private static Uri First { get; } = new("http://127.0.0.1:2379/");

    private static Uri Second { get; } = new("http://127.0.0.2:2379/");

    private static EtcdSettings DefaultSettings { get; } =
        new([First, Second], EtcdTestScope.KeyPrefix);

    private static byte[] Redirect =>
        (
            "HTTP/1.1 307 Temporary Redirect\r\n"u8
            + "Location: http://127.0.0.9:2379/v3/kv/range\r\n"u8
            + "Content-Length: 0\r\n"u8
            + "Connection: close\r\n\r\n"u8
        ).ToArray();

    private static UTF8Encoding StrictUtf8 { get; } = new(false, true);

    private StubHandler Handler { get; } = new();

    private EtcdTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private static EtcdRangeRequest RangeRequest() => new() { Key = "k/"u8.ToArray() };

    private static EtcdPutRequest PutRequest() =>
        new() { Key = "k/"u8.ToArray(), Value = "v"u8.ToArray() };

    private static Func<CancellationToken, Task<HttpResponseMessage>> Respond(
        HttpStatusCode status,
        string json
    ) =>
        _ =>
        {
            var content = new StringContent(json, StrictUtf8, "application/json");
            var response = new HttpResponseMessage(status) { Content = content };
            return Task.FromResult(response);
        };

    private static Func<CancellationToken, Task<HttpResponseMessage>> RespondWith(
        HttpContent content
    ) =>
        _ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            return Task.FromResult(response);
        };

    private static Func<CancellationToken, Task<HttpResponseMessage>> Fault(Exception exception) =>
        _ => Task.FromException<HttpResponseMessage>(exception);

    /// <summary>
    /// Builds an answer to the authentication of exactly the most bytes that the seam reads of one, and its token.
    /// </summary>
    private static (string Token, byte[] Answer) LongestAuthenticationAnswer()
    {
        const int jsonBytes = 12;
        var token = new string('t', EtcdServer.AuthenticationAnswerBytes - jsonBytes);
        var json = $$"""{"token":"{{token}}"}""";
        var answer = Encoding.UTF8.GetBytes(json);

        Assert.Equal(EtcdServer.AuthenticationAnswerBytes, answer.Length);
        return (token, answer);
    }

    /// <summary>
    /// Reads the bytes that a content holds, which stay in the memory it sends after the content is disposed, though
    /// every stream over it is closed.
    /// </summary>
    private static byte[] BytesOf(HttpContent content)
    {
        var sent = Assert.IsType<ReadOnlyMemoryContent>(content);
        var field = typeof(ReadOnlyMemoryContent).GetField(
            "_content",
            BindingFlags.Instance | BindingFlags.NonPublic
        );
        Assert.NotNull(field);
        var boxed = field.GetValue(sent);
        var memory = Assert.IsType<ReadOnlyMemory<byte>>(boxed);
        return memory.ToArray();
    }

    /// <summary>
    /// Sends a range that succeeds and returns the endpoint it went to, which is the endpoint of the next request.
    /// </summary>
    private async ValueTask<Uri> NextEndpointAsync(
        EtcdServer server,
        CancellationToken cancellationToken
    )
    {
        var ok = Respond(HttpStatusCode.OK, "{}");
        Handler.Answers.Enqueue(ok);
        var request = RangeRequest();

        await server.RangeAsync(request, cancellationToken);

        var sent = Handler.Uris[^1];
        var authority = sent.GetLeftPart(UriPartial.Authority);
        return new Uri(authority + "/");
    }

    /// <summary>
    /// Holds a range in the handler while another range meets a 401 and renews the token from t1 to t2, then lets the
    /// held range meet its own 401 and finish.
    /// </summary>
    private async ValueTask RenewWhileHeldAsync(
        EtcdServer server,
        CancellationToken cancellationToken
    )
    {
        var token1 = Respond(HttpStatusCode.OK, """{"token":"t1"}""");
        var unauthorized = Respond(HttpStatusCode.Unauthorized, """{"code":16}""");
        var token2 = Respond(HttpStatusCode.OK, """{"token":"t2"}""");
        var ok = Respond(HttpStatusCode.OK, "{}");
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var request = RangeRequest();
        Handler.Answers.Enqueue(token1);
        await server.AuthenticateAsync(cancellationToken);
        Handler.Answers.Enqueue(async sendToken =>
        {
            reached.SetResult();
            await release.Task.WaitAsync(sendToken);
            return await unauthorized(sendToken);
        });
        var held = server.RangeAsync(request, cancellationToken).AsTask();
        await reached.Task.WaitAsync(cancellationToken);
        Handler.Answers.Enqueue(unauthorized);
        Handler.Answers.Enqueue(token2);
        Handler.Answers.Enqueue(ok);
        await server.RangeAsync(request, cancellationToken);
        Handler.Answers.Enqueue(ok);

        release.SetResult();
        await held;
    }

    private EtcdServer CreateServer(
        EtcdSettings? settings = null,
        EtcdCredentials? credentials = null
    )
    {
        var client = new HttpClient(Handler) { Timeout = Timeout.InfiniteTimeSpan };
        var transport = EtcdTransport.FromHostClient(client);
        var server = new EtcdServer(transport, settings ?? DefaultSettings, credentials);
        Scope.Own(server);
        Scope.Own(transport);
        Scope.Own(client);
        return server;
    }

    #region RangeAsync Tests

    [Fact]
    public async Task RangeAsync_RemoteHttpEndpoint_ThrowsUnsupportedAndSendsNothing()
    {
        var endpoint = new Uri("http://etcd.example.com:2379/");
        var settings = new EtcdSettings([endpoint], "p/");
        var server = CreateServer(settings);
        var request = RangeRequest();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdEndpoints.UnencryptedMessage, exception.Message);
        Assert.Empty(Handler.Uris);
    }

    [Fact]
    public async Task RangeAsync_RemoteHttpEndpointAllowed_Sends()
    {
        var endpoint = new Uri("http://etcd.example.com:2379/");
        var settings = new EtcdSettings([endpoint], "p/") { AllowUnencryptedConnections = true };
        var server = CreateServer(settings);
        var ok = Respond(HttpStatusCode.OK, "{}");
        Handler.Answers.Enqueue(ok);
        var request = RangeRequest();

        await server.RangeAsync(request, TestContext.Current.CancellationToken);

        Assert.Single(Handler.Uris);
    }

    [Fact]
    public async Task RangeAsync_RequestOverMaxRequestBytes_ThrowsLimitExceededAndSendsNothing()
    {
        var server = CreateServer(DefaultSettings with { MaxRequestBytes = 1 });
        var request = RangeRequest();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(request, TestContext.Current.CancellationToken).AsTask()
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
        var ok = Respond(HttpStatusCode.OK, "{}");
        Handler.Answers.Enqueue(ok);
        var request = RangeRequest();

        await server.RangeAsync(request, TestContext.Current.CancellationToken);

        Assert.Single(Handler.Uris);
    }

    [Fact]
    public async Task RangeAsync_Request_PostsToTheRangePathOfTheFirstEndpoint()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, "{}");
        Handler.Answers.Enqueue(ok);
        var request = RangeRequest();

        await server.RangeAsync(request, TestContext.Current.CancellationToken);

        var uri = Assert.Single(Handler.Uris);
        Assert.Equal("http://127.0.0.1:2379/v3/kv/range", uri.OriginalString);
    }

    [Fact]
    public async Task RangeAsync_Request_SendsTheRequestAsJson()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, "{}");
        Handler.Answers.Enqueue(ok);
        var request = RangeRequest();

        await server.RangeAsync(request, TestContext.Current.CancellationToken);

        var body = Assert.Single(Handler.Bodies);
        Assert.Equal("""{"key":"ay8="}""", body);
    }

    [Fact]
    public async Task RangeAsync_Request_SendsTheJsonContentType()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, "{}");
        Handler.Answers.Enqueue(ok);
        var request = RangeRequest();

        await server.RangeAsync(request, TestContext.Current.CancellationToken);

        var contentType = Assert.Single(Handler.ContentTypes);
        Assert.Equal("application/json", contentType);
    }

    [Fact]
    public async Task RangeAsync_WithoutUser_SendsNoAuthorization()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, "{}");
        Handler.Answers.Enqueue(ok);
        var request = RangeRequest();

        await server.RangeAsync(request, TestContext.Current.CancellationToken);

        var authorization = Assert.Single(Handler.Authorizations);
        Assert.Null(authorization);
    }

    [Fact]
    public async Task RangeAsync_ConnectionError_IsKnownUnavailable()
    {
        var server = CreateServer();
        var refused = new HttpRequestException(HttpRequestError.ConnectionError, "refused");
        var fault = Fault(refused);
        Handler.Answers.Enqueue(fault);
        var request = RangeRequest();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task RangeAsync_ConnectionError_MovesToTheNextEndpoint()
    {
        var server = CreateServer();
        var refused = new HttpRequestException(HttpRequestError.ConnectionError, "refused");
        var fault = Fault(refused);
        Handler.Answers.Enqueue(fault);
        var request = RangeRequest();
        await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        var next = await NextEndpointAsync(server, TestContext.Current.CancellationToken);

        Assert.Equal(Second, next);
    }

    [Fact]
    public async Task RangeAsync_ResponseEnded_IsKnown()
    {
        var server = CreateServer();
        var ended = new HttpRequestException(HttpRequestError.ResponseEnded, "ended");
        var fault = Fault(ended);
        Handler.Answers.Enqueue(fault);
        var request = RangeRequest();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task RangeAsync_ServiceUnavailable_IsKnown()
    {
        var server = CreateServer();
        var unavailable = Respond(HttpStatusCode.ServiceUnavailable, "{}");
        Handler.Answers.Enqueue(unavailable);
        var request = RangeRequest();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task RangeAsync_WithUser_AuthenticatesFirst()
    {
        var credentials = new EtcdCredentials("u", "p");
        var server = CreateServer(credentials: credentials);
        var token = Respond(HttpStatusCode.OK, """{"token":"t1"}""");
        var ok = Respond(HttpStatusCode.OK, "{}");
        Handler.Answers.Enqueue(token);
        Handler.Answers.Enqueue(ok);
        var request = RangeRequest();

        await server.RangeAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal("http://127.0.0.1:2379/v3/auth/authenticate", Handler.Uris[0].OriginalString);
        Assert.Equal("""{"name":"u","password":"p"}""", Handler.Bodies[0]);
        Assert.Null(Handler.Authorizations[0]);
        Assert.Equal("http://127.0.0.1:2379/v3/kv/range", Handler.Uris[1].OriginalString);
        Assert.Equal("t1", Handler.Authorizations[1]);
    }

    [Fact]
    public async Task RangeAsync_WithUserAfterTheFirst_SendsTheKeptToken()
    {
        var credentials = new EtcdCredentials("u", "p");
        var server = CreateServer(credentials: credentials);
        var token = Respond(HttpStatusCode.OK, """{"token":"t1"}""");
        var ok = Respond(HttpStatusCode.OK, "{}");
        Handler.Answers.Enqueue(token);
        Handler.Answers.Enqueue(ok);
        Handler.Answers.Enqueue(ok);
        var request = RangeRequest();

        await server.RangeAsync(request, TestContext.Current.CancellationToken);
        await server.RangeAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal<string?>([null, "t1", "t1"], Handler.Authorizations);
    }

    [Fact]
    public async Task RangeAsync_WithUserAndUnauthorized_RenewsTheTokenAndSendsAgain()
    {
        var credentials = new EtcdCredentials("u", "p");
        var server = CreateServer(credentials: credentials);
        var token1 = Respond(HttpStatusCode.OK, """{"token":"t1"}""");
        var unauthorized = Respond(HttpStatusCode.Unauthorized, """{"code":16}""");
        var token2 = Respond(HttpStatusCode.OK, """{"token":"t2"}""");
        var ok = Respond(HttpStatusCode.OK, "{}");
        Handler.Answers.Enqueue(token1);
        Handler.Answers.Enqueue(unauthorized);
        Handler.Answers.Enqueue(token2);
        Handler.Answers.Enqueue(ok);
        var request = RangeRequest();

        await server.RangeAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal<string?>([null, "t1", null, "t2"], Handler.Authorizations);
    }

    [Fact]
    public async Task RangeAsync_WithUserAndUnauthorized_StaysOnTheEndpoint()
    {
        var credentials = new EtcdCredentials("u", "p");
        var server = CreateServer(credentials: credentials);
        var token1 = Respond(HttpStatusCode.OK, """{"token":"t1"}""");
        var unauthorized = Respond(HttpStatusCode.Unauthorized, """{"code":16}""");
        var token2 = Respond(HttpStatusCode.OK, """{"token":"t2"}""");
        var ok = Respond(HttpStatusCode.OK, "{}");
        Handler.Answers.Enqueue(token1);
        Handler.Answers.Enqueue(unauthorized);
        Handler.Answers.Enqueue(token2);
        Handler.Answers.Enqueue(ok);
        var request = RangeRequest();
        await server.RangeAsync(request, TestContext.Current.CancellationToken);

        var next = await NextEndpointAsync(server, TestContext.Current.CancellationToken);

        Assert.Equal(First, next);
    }

    [Fact]
    public async Task RangeAsync_WithUserAndTwoUnauthorized_IsAccessDenied()
    {
        var credentials = new EtcdCredentials("u", "p");
        var server = CreateServer(credentials: credentials);
        var token1 = Respond(HttpStatusCode.OK, """{"token":"t1"}""");
        var unauthorized = Respond(HttpStatusCode.Unauthorized, """{"code":16}""");
        var token2 = Respond(HttpStatusCode.OK, """{"token":"t2"}""");
        Handler.Answers.Enqueue(token1);
        Handler.Answers.Enqueue(unauthorized);
        Handler.Answers.Enqueue(token2);
        Handler.Answers.Enqueue(unauthorized);
        var request = RangeRequest();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.AccessDenied, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal<string?>([null, "t1", null, "t2"], Handler.Authorizations);
    }

    [Fact]
    public async Task RangeAsync_WithoutUserAndUnauthorized_IsAccessDeniedWithoutRenewing()
    {
        var server = CreateServer();
        var unauthorized = Respond(HttpStatusCode.Unauthorized, """{"code":16}""");
        Handler.Answers.Enqueue(unauthorized);
        var request = RangeRequest();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.AccessDenied, exception.Code);
        Assert.Single(Handler.Uris);
    }

    [Fact]
    public async Task RangeAsync_WithUserHeldWhileAnotherRequestRenewedTheToken_WasSentWithTheTokenItStartedWith()
    {
        var credentials = new EtcdCredentials("u", "p");
        var server = CreateServer(credentials: credentials);

        await RenewWhileHeldAsync(server, TestContext.Current.CancellationToken);

        Assert.Equal("t1", Handler.Authorizations[1]);
    }

    [Fact]
    public async Task RangeAsync_WithUserAndAnotherRequestRenewedTheToken_SendsTheNewTokenWithoutAuthenticating()
    {
        var credentials = new EtcdCredentials("u", "p");
        var server = CreateServer(credentials: credentials);

        await RenewWhileHeldAsync(server, TestContext.Current.CancellationToken);

        var authentications = Handler.Uris.Count(uri =>
            uri.AbsolutePath == "/v3/auth/authenticate"
        );
        Assert.Equal(2, authentications);
        Assert.Equal("t2", Handler.Authorizations[^1]);
    }

    [Fact]
    public async Task RangeAsync_RemoteHttpEndpointWithUser_ThrowsUnsupportedAndSendsNothing()
    {
        var endpoint = new Uri("http://etcd.example.com:2379/");
        var settings = new EtcdSettings([endpoint], "p/");
        var credentials = new EtcdCredentials("u", "secret-password");
        var server = CreateServer(settings, credentials);
        var request = RangeRequest();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdEndpoints.UnencryptedMessage, exception.Message);
        Assert.Empty(Handler.Uris);
    }

    [Fact]
    public async Task RangeAsync_NotFound_IsKnownUnavailable()
    {
        var server = CreateServer();
        var notFound = Respond(HttpStatusCode.NotFound, "Not Found");
        Handler.Answers.Enqueue(notFound);
        var request = RangeRequest();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task RangeAsync_NotFound_MovesToTheNextEndpoint()
    {
        var server = CreateServer();
        var notFound = Respond(HttpStatusCode.NotFound, "Not Found");
        Handler.Answers.Enqueue(notFound);
        var request = RangeRequest();
        await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        var next = await NextEndpointAsync(server, TestContext.Current.CancellationToken);

        Assert.Equal(Second, next);
    }

    [Fact]
    public async Task RangeAsync_DeclaredLengthOverMaxResponseBytes_IsKnownLimitExceeded()
    {
        var server = CreateServer(DefaultSettings with { MaxResponseBytes = 8 });
        var body = "{}"u8.ToArray();
        var content = new StubContent(body, declaredLength: 9);
        var answer = RespondWith(content);
        Handler.Answers.Enqueue(answer);
        var request = RangeRequest();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Contains("longer than the 8 bytes", exception.Message);
    }

    [Fact]
    public async Task RangeAsync_DeclaredLengthOverTheLongestArray_IsKnownLimitExceeded()
    {
        var server = CreateServer(DefaultSettings with { MaxResponseBytes = int.MaxValue });
        var content = new StubContent([], declaredLength: int.MaxValue);
        var answer = RespondWith(content);
        Handler.Answers.Enqueue(answer);
        var request = RangeRequest();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        var longest = Array.MaxLength - 1;
        Assert.Contains($"longer than the {longest} bytes", exception.Message);
    }

    [Fact]
    public async Task RangeAsync_UndeclaredBodyAtMaxResponseBytes_IsRead()
    {
        var server = CreateServer(DefaultSettings with { MaxResponseBytes = 2 });
        var body = "{}"u8.ToArray();
        var content = new StubContent(body, declaredLength: null);
        var answer = RespondWith(content);
        Handler.Answers.Enqueue(answer);
        var request = RangeRequest();

        var response = await server.RangeAsync(request, TestContext.Current.CancellationToken);

        Assert.Empty(response.Kvs);
    }

    [Fact]
    public async Task RangeAsync_DeclaredLengthAtMaxResponseBytes_IsRead()
    {
        var server = CreateServer(DefaultSettings with { MaxResponseBytes = 2 });
        var body = "{}"u8.ToArray();
        var content = new StubContent(body, declaredLength: 2);
        var answer = RespondWith(content);
        Handler.Answers.Enqueue(answer);
        var request = RangeRequest();

        var response = await server.RangeAsync(request, TestContext.Current.CancellationToken);

        Assert.Empty(response.Kvs);
    }

    [Fact]
    public async Task RangeAsync_UndeclaredBodyPastTheFirstRent_IsReadWhole()
    {
        var server = CreateServer();
        var value = new byte[6_000];
        value.AsSpan().Fill(7);
        var encoded = Convert.ToBase64String(value);
        var json = $$"""{"kvs":[{"key":"YQ==","value":"{{encoded}}"}]}""";
        var body = Encoding.UTF8.GetBytes(json);
        var content = new StubContent(body, declaredLength: null);
        var answer = RespondWith(content);
        Handler.Answers.Enqueue(answer);
        var request = RangeRequest();

        var response = await server.RangeAsync(request, TestContext.Current.CancellationToken);

        var kv = Assert.Single(response.Kvs);
        Assert.Equal(value, kv.Value);
    }

    [Fact]
    public async Task RangeAsync_LongDeclaredLength_FirstReadAsksForAtMostTheFirstReadBytes()
    {
        const long declaredLength = 1_000_000;
        var server = CreateServer();
        var body = "{}"u8.ToArray();
        var stream = new AnswerStream(body);
        var content = new StreamContent(stream);
        content.Headers.ContentLength = declaredLength;
        var answer = RespondWith(content);
        Handler.Answers.Enqueue(answer);
        var request = RangeRequest();

        await server.RangeAsync(request, TestContext.Current.CancellationToken);

        var first = stream.Offered[0];
        Assert.InRange(first, 1, EtcdServer.FirstReadBytes);
    }

    [Fact]
    public async Task RangeAsync_DeclaredBodyPastTheFirstRead_IsReadWhole()
    {
        var server = CreateServer();
        var value = new byte[EtcdServer.FirstReadBytes];
        value.AsSpan().Fill(7);
        var encoded = Convert.ToBase64String(value);
        var json = $$"""{"kvs":[{"key":"YQ==","value":"{{encoded}}"}]}""";
        var body = Encoding.UTF8.GetBytes(json);
        var content = new StubContent(body, body.Length);
        var answer = RespondWith(content);
        Handler.Answers.Enqueue(answer);
        var request = RangeRequest();

        var response = await server.RangeAsync(request, TestContext.Current.CancellationToken);

        var kv = Assert.Single(response.Kvs);
        Assert.Equal(value, kv.Value);
    }

    [Fact]
    public async Task RangeAsync_RedirectThroughTheOwnHandler_IsKnownUnavailableAndFollowsNothing()
    {
        List<string> hosts = [];
        using var handler = EtcdTransport.CreateHandler();
        handler.ConnectCallback = (context, _) =>
        {
            hosts.Add(context.DnsEndPoint.Host);
            Stream connection = new AnswerStream(Redirect);
            return ValueTask.FromResult(connection);
        };
        using var client = new HttpClient(handler, disposeHandler: false)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        using var transport = EtcdTransport.FromHostClient(client);
        using var server = new EtcdServer(transport, DefaultSettings, null);
        var request = RangeRequest();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.RangeAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Contains("answered 307", exception.Message);
        var host = Assert.Single(hosts);
        Assert.Equal("127.0.0.1", host);
    }

    [Fact]
    public async Task RangeAsync_WithUserAndADeclaredTokenAnswerAtTheLimit_SendsTheToken()
    {
        var credentials = new EtcdCredentials("u", "p");
        var server = CreateServer(credentials: credentials);
        var (token, longest) = LongestAuthenticationAnswer();
        var content = new StubContent(longest, longest.Length);
        var answer = RespondWith(content);
        var ok = Respond(HttpStatusCode.OK, "{}");
        Handler.Answers.Enqueue(answer);
        Handler.Answers.Enqueue(ok);
        var request = RangeRequest();

        await server.RangeAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal<string?>([null, token], Handler.Authorizations);
    }

    [Fact]
    public async Task RangeAsync_WithUserAndAnUndeclaredTokenAnswerAtTheLimit_SendsTheToken()
    {
        var credentials = new EtcdCredentials("u", "p");
        var server = CreateServer(credentials: credentials);
        var (token, longest) = LongestAuthenticationAnswer();
        var stream = new AnswerStream(longest);
        var content = new StreamContent(stream);
        var answer = RespondWith(content);
        var ok = Respond(HttpStatusCode.OK, "{}");
        Handler.Answers.Enqueue(answer);
        Handler.Answers.Enqueue(ok);
        var request = RangeRequest();

        await server.RangeAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal<string?>([null, token], Handler.Authorizations);
    }

    #endregion

    #region IsAbsentAsync Tests

    [Theory]
    [InlineData("0", true)]
    [InlineData("1", false)]
    public async Task IsAbsentAsync_CountOfTheKey_IsAbsentOnlyWhenItIsZero(
        string count,
        bool expected
    )
    {
        var server = CreateServer();
        var answer = Respond(
            HttpStatusCode.OK,
            $$"""{"header":{"revision":"5"},"count":"{{count}}"}"""
        );
        Handler.Answers.Enqueue(answer);
        var name = "k/"u8.ToArray();

        var absent = await server.IsAbsentAsync(name, TestContext.Current.CancellationToken);

        Assert.Equal(expected, absent);
        var body = Assert.Single(Handler.Bodies);
        Assert.Contains("\"count_only\":true", body);
    }

    #endregion

    #region PutAsync Tests

    [Fact]
    public async Task PutAsync_UndeclaredBodyOverMaxResponseBytes_IsUnknownLimitExceeded()
    {
        var server = CreateServer(DefaultSettings with { MaxResponseBytes = 8 });
        var body = """{"a":"b"}"""u8.ToArray();
        var content = new StubContent(body, declaredLength: null);
        var answer = RespondWith(content);
        Handler.Answers.Enqueue(answer);
        var request = PutRequest();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.True(exception.OutcomeUnknown);
        Assert.Contains("longer than the 8 bytes", exception.Message);
    }

    [Fact]
    public async Task PutAsync_BodyReadFails_IsUnknownUnavailable()
    {
        var server = CreateServer();
        var reset = new IOException("reset");
        var content = new StubContent([], declaredLength: null, reset);
        var answer = RespondWith(content);
        Handler.Answers.Enqueue(answer);
        var request = PutRequest();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task PutAsync_BodyReadFails_KeepsTheReadFailureAsTheCause()
    {
        var server = CreateServer();
        var reset = new IOException("reset");
        var content = new StubContent([], declaredLength: null, reset);
        var answer = RespondWith(content);
        Handler.Answers.Enqueue(answer);
        var request = PutRequest();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Same(reset, exception.InnerException);
    }

    [Fact]
    public async Task PutAsync_BodyReadFails_MovesToTheNextEndpoint()
    {
        var server = CreateServer();
        var reset = new IOException("reset");
        var content = new StubContent([], declaredLength: null, reset);
        var answer = RespondWith(content);
        Handler.Answers.Enqueue(answer);
        var request = PutRequest();
        await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        var next = await NextEndpointAsync(server, TestContext.Current.CancellationToken);

        Assert.Equal(Second, next);
    }

    [Fact]
    public async Task PutAsync_ResponseEnded_IsUnknown()
    {
        var server = CreateServer();
        var ended = new HttpRequestException(HttpRequestError.ResponseEnded, "ended");
        var fault = Fault(ended);
        Handler.Answers.Enqueue(fault);
        var request = PutRequest();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task PutAsync_Timeout_IsUnknownWithACancellationInner()
    {
        var timeout = TimeSpan.FromMilliseconds(50);
        var settings = DefaultSettings with { RequestTimeout = timeout };
        var server = CreateServer(settings);
        Handler.Answers.Enqueue(async cancellationToken =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var request = PutRequest();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(request, TestContext.Current.CancellationToken).AsTask()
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
        var request = PutRequest();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            server.PutAsync(request, source.Token).AsTask()
        );
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, CoordinationErrorCodes.Unavailable, true)]
    [InlineData(HttpStatusCode.GatewayTimeout, CoordinationErrorCodes.Unavailable, true)]
    [InlineData(HttpStatusCode.TooManyRequests, CoordinationErrorCodes.Unavailable, false)]
    [InlineData(HttpStatusCode.BadRequest, CoordinationErrorCodes.LimitExceeded, false)]
    [InlineData(HttpStatusCode.Forbidden, CoordinationErrorCodes.AccessDenied, false)]
    public async Task PutAsync_Status_IsClassified(
        HttpStatusCode status,
        string code,
        bool outcomeUnknown
    )
    {
        var server = CreateServer();
        var response = Respond(status, """{"code":14,"message":"no leader"}""");
        Handler.Answers.Enqueue(response);
        var request = PutRequest();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(code, exception.Code);
        Assert.Equal(outcomeUnknown, exception.OutcomeUnknown);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task PutAsync_Status_CarriesEtcdsMessage(HttpStatusCode status)
    {
        var server = CreateServer();
        var response = Respond(status, """{"code":14,"message":"no leader"}""");
        Handler.Answers.Enqueue(response);
        var request = PutRequest();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Contains("no leader", exception.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, true)]
    [InlineData(HttpStatusCode.GatewayTimeout, true)]
    [InlineData(HttpStatusCode.TooManyRequests, true)]
    [InlineData(HttpStatusCode.BadRequest, false)]
    [InlineData(HttpStatusCode.Forbidden, false)]
    public async Task PutAsync_Status_MovesToTheNextEndpointUnlessEtcdAnswered(
        HttpStatusCode status,
        bool moves
    )
    {
        var server = CreateServer();
        var response = Respond(status, """{"code":14,"message":"no leader"}""");
        Handler.Answers.Enqueue(response);
        var request = PutRequest();
        await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        var next = await NextEndpointAsync(server, TestContext.Current.CancellationToken);

        var expected = moves ? Second : First;
        Assert.Equal(expected, next);
    }

    [Fact]
    public async Task PutAsync_NotFoundWithALease_ThrowsLeaseNotFound()
    {
        var server = CreateServer();
        var notFound = Respond(
            HttpStatusCode.NotFound,
            """{"code":5,"message":"lease not found"}"""
        );
        Handler.Answers.Enqueue(notFound);
        var request = new EtcdPutRequest
        {
            Key = "k/"u8.ToArray(),
            Value = "v"u8.ToArray(),
            Lease = 7,
        };

        var exception = await Assert.ThrowsAsync<EtcdLeaseNotFoundException>(() =>
            server.PutAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Contains("lease not found", exception.Message);
    }

    [Fact]
    public async Task PutAsync_NotFoundWithALease_StaysOnTheEndpoint()
    {
        var server = CreateServer();
        var notFound = Respond(
            HttpStatusCode.NotFound,
            """{"code":5,"message":"lease not found"}"""
        );
        Handler.Answers.Enqueue(notFound);
        var request = new EtcdPutRequest
        {
            Key = "k/"u8.ToArray(),
            Value = "v"u8.ToArray(),
            Lease = 7,
        };
        await Assert.ThrowsAsync<EtcdLeaseNotFoundException>(() =>
            server.PutAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        var next = await NextEndpointAsync(server, TestContext.Current.CancellationToken);

        Assert.Equal(First, next);
    }

    [Fact]
    public async Task PutAsync_NotFoundWithoutALease_IsUnknownUnavailable()
    {
        var server = CreateServer();
        var notFound = Respond(HttpStatusCode.NotFound, "Not Found");
        Handler.Answers.Enqueue(notFound);
        var request = PutRequest();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task PutAsync_NotFoundWithoutALease_MovesToTheNextEndpoint()
    {
        var server = CreateServer();
        var notFound = Respond(HttpStatusCode.NotFound, "Not Found");
        Handler.Answers.Enqueue(notFound);
        var request = PutRequest();
        await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        var next = await NextEndpointAsync(server, TestContext.Current.CancellationToken);

        Assert.Equal(Second, next);
    }

    [Fact]
    public async Task PutAsync_OkWithAnUnparsableBody_IsUnknown()
    {
        var server = CreateServer();
        var html = Respond(HttpStatusCode.OK, "<html>");
        Handler.Answers.Enqueue(html);
        var request = PutRequest();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
        Assert.IsType<JsonException>(exception.InnerException);
    }

    [Fact]
    public async Task PutAsync_WithUserAndATokenlessAuthenticationAnswer_IsKnownUnavailableAndSendsNoPut()
    {
        var credentials = new EtcdCredentials("u", "p");
        var server = CreateServer(credentials: credentials);
        var ok = Respond(HttpStatusCode.OK, "{}");
        Handler.Answers.Enqueue(ok);
        var request = PutRequest();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        var uri = Assert.Single(Handler.Uris);
        Assert.Equal("http://127.0.0.1:2379/v3/auth/authenticate", uri.OriginalString);
    }

    #endregion

    #region TxnAsync Tests

    [Fact]
    public async Task TxnAsync_NotFoundWithANestedPutWithALease_ThrowsLeaseNotFound()
    {
        var server = CreateServer();
        var notFound = Respond(
            HttpStatusCode.NotFound,
            """{"code":5,"message":"lease not found"}"""
        );
        Handler.Answers.Enqueue(notFound);
        var put = new EtcdPutRequest { Key = "k/"u8.ToArray(), Lease = 7 };
        var inner = new EtcdTxnRequest { Failure = [new EtcdRequestOp { RequestPut = put }] };
        var request = new EtcdTxnRequest { Success = [new EtcdRequestOp { RequestTxn = inner }] };

        var exception = await Assert.ThrowsAsync<EtcdLeaseNotFoundException>(() =>
            server.TxnAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Contains("lease not found", exception.Message);
    }

    [Fact]
    public async Task TxnAsync_NotFoundWithANestedPutWithALease_StaysOnTheEndpoint()
    {
        var server = CreateServer();
        var notFound = Respond(
            HttpStatusCode.NotFound,
            """{"code":5,"message":"lease not found"}"""
        );
        Handler.Answers.Enqueue(notFound);
        var put = new EtcdPutRequest { Key = "k/"u8.ToArray(), Lease = 7 };
        var inner = new EtcdTxnRequest { Failure = [new EtcdRequestOp { RequestPut = put }] };
        var request = new EtcdTxnRequest { Success = [new EtcdRequestOp { RequestTxn = inner }] };
        await Assert.ThrowsAsync<EtcdLeaseNotFoundException>(() =>
            server.TxnAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        var next = await NextEndpointAsync(server, TestContext.Current.CancellationToken);

        Assert.Equal(First, next);
    }

    [Fact]
    public async Task TxnAsync_NotFoundWithoutALease_IsUnknownUnavailable()
    {
        var server = CreateServer();
        var notFound = Respond(HttpStatusCode.NotFound, "Not Found");
        Handler.Answers.Enqueue(notFound);
        var put = new EtcdPutRequest { Key = "k/"u8.ToArray() };
        var request = new EtcdTxnRequest { Success = [new EtcdRequestOp { RequestPut = put }] };

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.TxnAsync(request, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
    }

    #endregion

    #region TxnBoundAsync Tests

    [Fact]
    public async Task TxnBoundAsync_NullRequest_Throws()
    {
        var server = CreateServer();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            server.TxnBoundAsync(null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("request", exception.ParamName);
    }

    [Fact]
    public async Task TxnBoundAsync_NotFoundWithAPutWithALease_ReturnsNull()
    {
        var server = CreateServer();
        var notFound = Respond(
            HttpStatusCode.NotFound,
            """{"code":5,"message":"lease not found"}"""
        );
        Handler.Answers.Enqueue(notFound);
        var put = new EtcdPutRequest { Key = "k/"u8.ToArray(), Lease = 7 };
        var request = new EtcdTxnRequest { Success = [new EtcdRequestOp { RequestPut = put }] };

        var response = await server.TxnBoundAsync(request, TestContext.Current.CancellationToken);

        Assert.Null(response);
    }

    [Fact]
    public async Task TxnBoundAsync_Succeeded_ReturnsTheAnswer()
    {
        var server = CreateServer();
        var answer = Respond(HttpStatusCode.OK, """{"header":{"revision":"5"},"succeeded":true}""");
        Handler.Answers.Enqueue(answer);
        var put = new EtcdPutRequest { Key = "k/"u8.ToArray(), Lease = 7 };
        var request = new EtcdTxnRequest { Success = [new EtcdRequestOp { RequestPut = put }] };

        var response = await server.TxnBoundAsync(request, TestContext.Current.CancellationToken);

        Assert.NotNull(response);
        Assert.True(response.Succeeded);
    }

    #endregion

    #region LeaseRevokeAsync Tests

    [Fact]
    public async Task LeaseRevokeAsync_NotFound_ThrowsLeaseNotFound()
    {
        var server = CreateServer();
        var notFound = Respond(
            HttpStatusCode.NotFound,
            """{"code":5,"message":"lease not found"}"""
        );
        Handler.Answers.Enqueue(notFound);

        var exception = await Assert.ThrowsAsync<EtcdLeaseNotFoundException>(() =>
            server.LeaseRevokeAsync(7, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Contains("lease not found", exception.Message);
    }

    #endregion

    #region StatusAsync Tests

    [Fact]
    public async Task StatusAsync_NotFound_IsKnownUnavailable()
    {
        var server = CreateServer();
        var notFound = Respond(HttpStatusCode.NotFound, "Not Found");
        Handler.Answers.Enqueue(notFound);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.StatusAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task StatusAsync_NotFound_MovesToTheNextEndpoint()
    {
        var server = CreateServer();
        var notFound = Respond(HttpStatusCode.NotFound, "Not Found");
        Handler.Answers.Enqueue(notFound);
        await Assert.ThrowsAsync<CoordinationException>(() =>
            server.StatusAsync(TestContext.Current.CancellationToken).AsTask()
        );

        var next = await NextEndpointAsync(server, TestContext.Current.CancellationToken);

        Assert.Equal(Second, next);
    }

    #endregion

    #region AuthenticateAsync Tests

    [Fact]
    public async Task AuthenticateAsync_BadRequest_IsAccessDeniedWithoutThePassword()
    {
        var credentials = new EtcdCredentials("u", "secret-password");
        var server = CreateServer(credentials: credentials);
        var badRequest = Respond(
            HttpStatusCode.BadRequest,
            """{"code":3,"message":"invalid auth"}"""
        );
        Handler.Answers.Enqueue(badRequest);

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
        var credentials = new EtcdCredentials("u", "p");
        var server = CreateServer(credentials: credentials);
        var ok = Respond(HttpStatusCode.OK, "{}");
        Handler.Answers.Enqueue(ok);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.AuthenticateAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task AuthenticateAsync_RemoteHttpEndpointWithUser_ThrowsUnsupportedAndSendsNothing()
    {
        var endpoint = new Uri("http://etcd.example.com:2379/");
        var settings = new EtcdSettings([endpoint], "p/");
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
        var endpoint = new Uri("http://etcd.example.com:2379/");
        var settings = new EtcdSettings([endpoint], "p/") { AllowUnencryptedConnections = true };
        var credentials = new EtcdCredentials("u", "secret-password");
        var server = CreateServer(settings, credentials);
        var token = Respond(HttpStatusCode.OK, """{"token":"t1"}""");
        Handler.Answers.Enqueue(token);

        await server.AuthenticateAsync(TestContext.Current.CancellationToken);

        var uri = Assert.Single(Handler.Uris);
        Assert.Equal("http://etcd.example.com:2379/v3/auth/authenticate", uri.OriginalString);
    }

    [Fact]
    public async Task AuthenticateAsync_AfterTheRequestIsSent_ZeroesTheBodyItSent()
    {
        var credentials = new EtcdCredentials("u", "secret-password");
        var server = CreateServer(credentials: credentials);
        var token = Respond(HttpStatusCode.OK, """{"token":"t1"}""");
        Handler.Answers.Enqueue(token);

        await server.AuthenticateAsync(TestContext.Current.CancellationToken);

        var body = Assert.Single(Handler.Bodies);
        Assert.Contains("secret-password", body);
        var content = Assert.Single(Handler.Contents);
        var remains = BytesOf(content);
        Assert.NotEmpty(remains);
        Assert.All(remains, x => Assert.Equal(0, x));
    }

    [Fact]
    public async Task AuthenticateAsync_WhenEtcdRefusesTheUser_ZeroesTheBodyItSent()
    {
        var credentials = new EtcdCredentials("u", "secret-password");
        var server = CreateServer(credentials: credentials);
        var badRequest = Respond(
            HttpStatusCode.BadRequest,
            """{"code":3,"message":"invalid auth"}"""
        );
        Handler.Answers.Enqueue(badRequest);

        await Assert.ThrowsAsync<CoordinationException>(() =>
            server.AuthenticateAsync(TestContext.Current.CancellationToken).AsTask()
        );

        var body = Assert.Single(Handler.Bodies);
        Assert.Contains("secret-password", body);
        var content = Assert.Single(Handler.Contents);
        var remains = BytesOf(content);
        Assert.NotEmpty(remains);
        Assert.All(remains, x => Assert.Equal(0, x));
    }

    [Fact]
    public async Task AuthenticateAsync_AfterTheAnswerIsRead_ZeroesTheBytesThatHeldTheToken()
    {
        var credentials = new EtcdCredentials("u", "p");
        var server = CreateServer(credentials: credentials);
        var token = """{"token":"secret-token"}"""u8.ToArray();
        var stream = new AnswerStream(token);
        var content = new StreamContent(stream);
        var answer = RespondWith(content);
        Handler.Answers.Enqueue(answer);

        await server.AuthenticateAsync(TestContext.Current.CancellationToken);

        var filled = Assert.Single(stream.Filled);
        var remains = filled.ToArray();
        Assert.NotEmpty(remains);
        Assert.All(remains, x => Assert.Equal(0, x));
    }

    [Fact]
    public async Task AuthenticateAsync_AnswerOverTheAuthenticationLimit_IsKnownLimitExceeded()
    {
        var credentials = new EtcdCredentials("u", "p");
        var server = CreateServer(credentials: credentials);
        const long declaredLength = EtcdServer.AuthenticationAnswerBytes + 1;
        var content = new StubContent([], declaredLength);
        var answer = RespondWith(content);
        Handler.Answers.Enqueue(answer);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.AuthenticateAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Contains(
            "the answer to the authentication is longer than the 16384 bytes",
            exception.Message
        );
    }

    [Fact]
    public async Task AuthenticateAsync_UndeclaredAnswerOverTheAuthenticationLimit_IsKnownLimitExceeded()
    {
        var credentials = new EtcdCredentials("u", "p");
        var server = CreateServer(credentials: credentials);
        var longest = new byte[EtcdServer.AuthenticationAnswerBytes + 1];
        var stream = new AnswerStream(longest);
        var content = new StreamContent(stream);
        var answer = RespondWith(content);
        Handler.Answers.Enqueue(answer);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.AuthenticateAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    #endregion

    #region LeaseKeepAliveAsync Tests

    [Fact]
    public async Task LeaseKeepAliveAsync_EmptyAnswer_IsUnknown()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, "{}");
        Handler.Answers.Enqueue(ok);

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

        public List<HttpContent> Contents { get; } = [];

        public List<string?> ContentTypes { get; } = [];

        public List<string?> Authorizations { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            var uri = request.RequestUri
                ?? throw new InvalidOperationException("The request has no URI.");
            Uris.Add(uri);
            if (request.Content is { } sent)
            {
                Contents.Add(sent);
            }

            var body = request.Content is { } content
                ? await content.ReadAsStringAsync(cancellationToken)
                : string.Empty;
            Bodies.Add(body);
            var contentType = request.Content?.Headers.ContentType?.ToString();
            ContentTypes.Add(contentType);
            var authorization = request.Headers.TryGetValues("Authorization", out var values)
                ? Assert.Single(values)
                : null;
            Authorizations.Add(authorization);

            if (!Answers.TryDequeue(out var answer))
            {
                throw new InvalidOperationException("The test queued no answer for this request.");
            }

            return await answer(cancellationToken);
        }
    }

    private sealed class StubContent(byte[] body, long? declaredLength, Exception? readFault = null)
        : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(body).AsTask();

        protected override Task<Stream> CreateContentReadStreamAsync() =>
            readFault is null
                ? base.CreateContentReadStreamAsync()
                : Task.FromException<Stream>(readFault);

        protected override bool TryComputeLength(out long length)
        {
            length = declaredLength ?? 0;
            return declaredLength is not null;
        }
    }

    private sealed class AnswerStream(byte[] answer) : Stream
    {
        private int Sent { get; set; }

        public List<Memory<byte>> Filled { get; } = [];

        public List<int> Offered { get; } = [];

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var destination = buffer.AsMemory(offset, count);
            return Fill(destination);
        }

        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default
        )
        {
            var read = Fill(buffer);
            return ValueTask.FromResult(read);
        }

        public override void Write(byte[] buffer, int offset, int count) { }

        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default
        ) => ValueTask.CompletedTask;

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        private int Fill(Memory<byte> destination)
        {
            Offered.Add(destination.Length);
            var rest = answer.AsMemory(Sent);
            var length = Math.Min(rest.Length, destination.Length);
            var source = rest[..length];
            var target = destination[..length];
            source.CopyTo(target);
            Sent += length;
            if (length > 0)
            {
                Filled.Add(target);
            }
            return length;
        }
    }
}
