// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Net;
using System.Text;
using NCode.Coordination.Consul.Tests.Servers;

namespace NCode.Coordination.Consul.Server.Tests;

public sealed class ConsulServerTests : IDisposable
{
    private static Uri Address { get; } = new("http://127.0.0.1:8500/");

    private static UTF8Encoding StrictUtf8 { get; } = new(false, true);

    private static ConsulSettings DefaultSettings =>
        new(Address, ConsulTestScope.KeyPrefix) { Token = "t", Datacenter = "dc2" };

    private static ConsulSettings PlainSettings => new(Address, ConsulTestScope.KeyPrefix);

    private StubHandler Handler { get; } = new();

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private static Func<CancellationToken, Task<HttpResponseMessage>> Respond(
        HttpStatusCode status,
        string text,
        string? index = null
    ) =>
        _ =>
        {
            var content = new StringContent(text, StrictUtf8, "text/plain");
            var response = new HttpResponseMessage(status) { Content = content };
            if (index is not null)
            {
                response.Headers.Add(ConsulServer.IndexHeader, index);
            }

            return Task.FromResult(response);
        };

    private static Func<CancellationToken, Task<HttpResponseMessage>> RespondWith(
        HttpContent content,
        HttpStatusCode status = HttpStatusCode.OK
    ) =>
        _ =>
        {
            var response = new HttpResponseMessage(status) { Content = content };
            return Task.FromResult(response);
        };

    private static Func<CancellationToken, Task<HttpResponseMessage>> Fault(Exception exception) =>
        _ => Task.FromException<HttpResponseMessage>(exception);

    private ConsulServer CreateServer(ConsulSettings? settings = null)
    {
        var client = new HttpClient(Handler) { Timeout = Timeout.InfiniteTimeSpan };
        var transport = ConsulTransport.FromHostClient(client);
        var server = new ConsulServer(transport, settings ?? DefaultSettings);
        Scope.Own(transport);
        Scope.Own(client);
        return server;
    }

    #region ReadAsync Tests

    [Fact]
    public async Task ReadAsync_RemoteHttpAddress_ThrowsUnsupportedAndSendsNothing()
    {
        var address = new Uri("http://consul.example.com:8500/");
        var settings = new ConsulSettings(address, "p/");
        var server = CreateServer(settings);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.ReadAsync("a/", default, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(ConsulAddress.UnencryptedMessage, exception.Message);
        Assert.Empty(Handler.Uris);
    }

    [Fact]
    public async Task ReadAsync_RemoteHttpAddressAllowed_Sends()
    {
        var address = new Uri("http://consul.example.com:8500/");
        var settings = new ConsulSettings(address, "p/") { AllowUnencryptedConnections = true };
        var server = CreateServer(settings);
        var notFound = Respond(HttpStatusCode.NotFound, string.Empty);
        Handler.Answers.Enqueue(notFound);

        await server.ReadAsync("a/", default, TestContext.Current.CancellationToken);

        Assert.Single(Handler.Uris);
    }

    [Fact]
    public async Task ReadAsync_Consistent_SendsTheQueryTheTokenAndTheDatacenter()
    {
        var server = CreateServer();
        const string json =
            "[{\"LockIndex\":0,\"Key\":\"a/\",\"Flags\":5,\"Value\":\"AQI=\",\"CreateIndex\":3,\"ModifyIndex\":4}]";
        var ok = Respond(HttpStatusCode.OK, json, "7");
        Handler.Answers.Enqueue(ok);
        var read = new ConsulRead { Consistent = true };

        var result = await server.ReadAsync("a/", read, TestContext.Current.CancellationToken);

        var uri = Assert.Single(Handler.Uris);
        Assert.Equal("http://127.0.0.1:8500/v1/kv/a/?consistent&dc=dc2", uri.OriginalString);
        var method = Assert.Single(Handler.Methods);
        Assert.Equal(HttpMethod.Get, method);
        Assert.Equal<string?>(["t"], Handler.Tokens);
        var entry = Assert.Single(result.Entries);
        Assert.Equal("a/", entry.Key);
        Assert.NotNull(entry.Value);
        Assert.Equal<byte>([1, 2], entry.Value);
        Assert.Equal(7UL, result.Index);
    }

    [Fact]
    public async Task ReadAsync_RecurseWithoutTokenAndDatacenter_SendsNoHeaderAndNoDatacenter()
    {
        var server = CreateServer(PlainSettings);
        var ok = Respond(HttpStatusCode.OK, "[]");
        Handler.Answers.Enqueue(ok);
        var read = new ConsulRead { Recurse = true };

        var result = await server.ReadAsync("a/", read, TestContext.Current.CancellationToken);

        var uri = Assert.Single(Handler.Uris);
        Assert.Equal("http://127.0.0.1:8500/v1/kv/a/?recurse", uri.OriginalString);
        Assert.Equal<string?>([null], Handler.Tokens);
        Assert.Empty(result.Entries);
        Assert.Equal(0UL, result.Index);
    }

    [Fact]
    public async Task ReadAsync_NotFound_ReadsNoEntryAndItsIndex()
    {
        var server = CreateServer();
        var notFound = Respond(HttpStatusCode.NotFound, string.Empty, "9");
        Handler.Answers.Enqueue(notFound);

        var result = await server.ReadAsync("a/", default, TestContext.Current.CancellationToken);

        Assert.Empty(result.Entries);
        Assert.Equal(9UL, result.Index);
    }

    [Fact]
    public async Task ReadAsync_WaitIndexZero_SendsTheIndexOneAndTheWait()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, "[]", "12");
        Handler.Answers.Enqueue(ok);
        var read = new ConsulRead { WaitIndex = 0 };

        await server.ReadAsync("a/", read, TestContext.Current.CancellationToken);

        var uri = Assert.Single(Handler.Uris);
        Assert.Equal(
            "http://127.0.0.1:8500/v1/kv/a/?index=1&wait=50000ms&dc=dc2",
            uri.OriginalString
        );
    }

    [Fact]
    public async Task ReadAsync_RecurseAndWaitIndex_SendsThePartsInOrder()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, "[]");
        Handler.Answers.Enqueue(ok);
        var read = new ConsulRead { Recurse = true, WaitIndex = 41 };

        await server.ReadAsync("a/", read, TestContext.Current.CancellationToken);

        var uri = Assert.Single(Handler.Uris);
        Assert.Equal(
            "http://127.0.0.1:8500/v1/kv/a/?recurse&index=41&wait=50000ms&dc=dc2",
            uri.OriginalString
        );
    }

    [Fact]
    public async Task ReadAsync_ConsistentAndWaitIndex_ThrowsArgumentExceptionAndSendsNothing()
    {
        var server = CreateServer();
        var read = new ConsulRead { Consistent = true, WaitIndex = 3 };

        await Assert.ThrowsAsync<ArgumentException>(() =>
            server.ReadAsync("a/", read, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Empty(Handler.Uris);
    }

    [Fact]
    public async Task ReadAsync_BlockingRead_IsGivenTheBlockingTimeout()
    {
        var settings = new ConsulSettings(Address, "p/")
        {
            RequestTimeout = TimeSpan.FromMilliseconds(200),
            BlockingWait = TimeSpan.FromSeconds(1),
        };
        var server = CreateServer(settings);
        var ok = Respond(HttpStatusCode.OK, "[]");
        Handler.Answers.Enqueue(async cancellationToken =>
        {
            await Task.Delay(400, cancellationToken);
            return await ok(cancellationToken);
        });
        var read = new ConsulRead { WaitIndex = 1 };

        var result = await server.ReadAsync("a/", read, TestContext.Current.CancellationToken);

        Assert.Empty(result.Entries);
    }

    [Fact]
    public async Task ReadAsync_IndexThatIsNotANumber_IsUnavailable()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, "[]", "x");
        Handler.Answers.Enqueue(ok);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.ReadAsync("a/", default, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task ReadAsync_ServiceUnavailable_IsKnown()
    {
        var server = CreateServer();
        var failed = Respond(HttpStatusCode.ServiceUnavailable, "No cluster leader");
        Handler.Answers.Enqueue(failed);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.ReadAsync("a/", default, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task ReadAsync_ResponseEnded_IsKnown()
    {
        var server = CreateServer();
        var ended = new HttpRequestException(HttpRequestError.ResponseEnded, "ended");
        var fault = Fault(ended);
        Handler.Answers.Enqueue(fault);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.ReadAsync("a/", default, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task ReadAsync_DeclaredLengthOverMaxResponseBytes_IsKnownLimitExceeded()
    {
        var settings = new ConsulSettings(Address, "p/") { MaxResponseBytes = 1_024 };
        var server = CreateServer(settings);
        var body = new string('a', 2_000);
        var big = Respond(HttpStatusCode.OK, body);
        Handler.Answers.Enqueue(big);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.ReadAsync("a/", default, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Contains("longer than the 1024 bytes", exception.Message);
    }

    [Fact]
    public async Task ReadAsync_UndeclaredBodyOverMaxResponseBytes_IsKnownLimitExceeded()
    {
        var settings = new ConsulSettings(Address, "p/") { MaxResponseBytes = 1_024 };
        var server = CreateServer(settings);
        var body = new byte[2_000];
        var content = new StubContent(body, declaredLength: null);
        var answer = RespondWith(content);
        Handler.Answers.Enqueue(answer);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.ReadAsync("a/", default, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task ReadAsync_UndeclaredBodyPastTheFirstRent_IsReadWhole()
    {
        var server = CreateServer();
        var value = new byte[6_000];
        value.AsSpan().Fill(7);
        var encoded = Convert.ToBase64String(value);
        var json = $$"""[{"Key":"a/","Value":"{{encoded}}"}]""";
        var body = Encoding.UTF8.GetBytes(json);
        var content = new StubContent(body, declaredLength: null);
        var answer = RespondWith(content);
        Handler.Answers.Enqueue(answer);

        var result = await server.ReadAsync("a/", default, TestContext.Current.CancellationToken);

        var entry = Assert.Single(result.Entries);
        Assert.Equal(value, entry.Value);
    }

    [Fact]
    public async Task ReadAsync_HtmlBody_IsUnavailable()
    {
        var server = CreateServer();
        var html = Respond(HttpStatusCode.OK, "<html>");
        Handler.Answers.Enqueue(html);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.ReadAsync("a/", default, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task ReadAsync_NullBody_IsUnavailable()
    {
        var server = CreateServer();
        var json = Respond(HttpStatusCode.OK, "null");
        Handler.Answers.Enqueue(json);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.ReadAsync("a/", default, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    #endregion

    #region KeysAsync Tests

    [Fact]
    public async Task KeysAsync_Prefix_SendsTheKeysQueryAndReadsTheKeys()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, """["p/_x/a/","p/_x/b"]""");
        Handler.Answers.Enqueue(ok);

        var keys = await server.KeysAsync("p/_x/", TestContext.Current.CancellationToken);

        var uri = Assert.Single(Handler.Uris);
        Assert.Equal(
            "http://127.0.0.1:8500/v1/kv/p/_x/?keys&separator=/&dc=dc2",
            uri.OriginalString
        );
        ImmutableArray<string> expected = ["p/_x/a/", "p/_x/b"];
        Assert.Equal(expected, keys);
    }

    [Fact]
    public async Task KeysAsync_NotFound_ReadsNoKey()
    {
        var server = CreateServer();
        var notFound = Respond(HttpStatusCode.NotFound, string.Empty);
        Handler.Answers.Enqueue(notFound);

        var keys = await server.KeysAsync("p/_x/", TestContext.Current.CancellationToken);

        Assert.Empty(keys);
    }

    #endregion

    #region PutAsync Tests

    [Fact]
    public async Task PutAsync_Value_SendsTheRawValueAsOctetStream()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, "true");
        Handler.Answers.Enqueue(ok);
        byte[] value = [1, 2];

        var written = await server.PutAsync("a/", value, TestContext.Current.CancellationToken);

        Assert.True(written);
        var uri = Assert.Single(Handler.Uris);
        Assert.Equal("http://127.0.0.1:8500/v1/kv/a/?dc=dc2", uri.OriginalString);
        var method = Assert.Single(Handler.Methods);
        Assert.Equal(HttpMethod.Put, method);
        var sent = Assert.Single(Handler.Bodies);
        Assert.Equal<byte>([1, 2], sent);
        var contentType = Assert.Single(Handler.ContentTypes);
        Assert.Equal("application/octet-stream", contentType);
        Assert.Equal<string?>(["t"], Handler.Tokens);
    }

    [Fact]
    public async Task PutAsync_False_ReturnsFalse()
    {
        var server = CreateServer();
        var no = Respond(HttpStatusCode.OK, "false");
        Handler.Answers.Enqueue(no);

        var written = await server.PutAsync(
            "a/",
            ReadOnlyMemory<byte>.Empty,
            TestContext.Current.CancellationToken
        );

        Assert.False(written);
    }

    [Fact]
    public async Task PutAsync_EmptyValue_SendsAnEmptyBody()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, "true");
        Handler.Answers.Enqueue(ok);

        await server.PutAsync(
            "a/",
            ReadOnlyMemory<byte>.Empty,
            TestContext.Current.CancellationToken
        );

        var sent = Assert.Single(Handler.Bodies);
        Assert.Empty(sent);
        var contentType = Assert.Single(Handler.ContentTypes);
        Assert.Equal("application/octet-stream", contentType);
    }

    [Fact]
    public async Task PutAsync_ValueOverMaxBodyBytes_ThrowsLimitExceededAndSendsNothing()
    {
        var server = CreateServer();
        var value = new byte[ConsulServer.MaxBodyBytes + 1];

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync("a/", value, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Empty(Handler.Uris);
    }

    [Fact]
    public async Task PutAsync_ValueAtMaxBodyBytes_Sends()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, "true");
        Handler.Answers.Enqueue(ok);
        var value = new byte[ConsulServer.MaxBodyBytes];

        await server.PutAsync("a/", value, TestContext.Current.CancellationToken);

        Assert.Single(Handler.Uris);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, CoordinationErrorCodes.Unsupported, false)]
    [InlineData(HttpStatusCode.Forbidden, CoordinationErrorCodes.AccessDenied, false)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, CoordinationErrorCodes.LimitExceeded, false)]
    [InlineData(HttpStatusCode.TooManyRequests, CoordinationErrorCodes.Unavailable, false)]
    [InlineData(HttpStatusCode.InternalServerError, CoordinationErrorCodes.Unavailable, true)]
    [InlineData(HttpStatusCode.NotFound, CoordinationErrorCodes.Unavailable, true)]
    [InlineData(HttpStatusCode.Conflict, CoordinationErrorCodes.Unavailable, true)]
    public async Task PutAsync_Status_IsClassified(
        HttpStatusCode status,
        string code,
        bool outcomeUnknown
    )
    {
        var server = CreateServer();
        var failed = Respond(status, "No cluster leader");
        Handler.Answers.Enqueue(failed);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync("a/", default, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(code, exception.Code);
        Assert.Equal(outcomeUnknown, exception.OutcomeUnknown);
    }

    [Fact]
    public async Task PutAsync_ForbiddenWithText_EndsTheMessageWithTheText()
    {
        var server = CreateServer();
        var denied = Respond(HttpStatusCode.Forbidden, "Permission denied");
        Handler.Answers.Enqueue(denied);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync("a/", default, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.EndsWith("answered 403: Permission denied", exception.Message);
    }

    [Fact]
    public async Task PutAsync_LongText_KeepsTheFirstMaxErrorTextLengthCharacters()
    {
        var server = CreateServer();
        var text = new string('x', ConsulServer.MaxErrorTextLength + 100);
        var failed = Respond(HttpStatusCode.InternalServerError, text);
        Handler.Answers.Enqueue(failed);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync("a/", default, TestContext.Current.CancellationToken).AsTask()
        );

        var expected = new string('x', ConsulServer.MaxErrorTextLength);
        Assert.EndsWith("answered 500: " + expected, exception.Message);
    }

    [Fact]
    public async Task PutAsync_TextThatIsNotUtf8_EndsTheMessageWithTheStatus()
    {
        var server = CreateServer();
        byte[] body = [0xFF, 0xFE];
        var content = new StubContent(body, body.Length);
        var answer = RespondWith(content, HttpStatusCode.InternalServerError);
        Handler.Answers.Enqueue(answer);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync("a/", default, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.EndsWith("answered 500.", exception.Message);
    }

    [Fact]
    public async Task PutAsync_ConnectionError_IsKnownUnavailable()
    {
        var server = CreateServer();
        var refused = new HttpRequestException(HttpRequestError.ConnectionError, "refused");
        var fault = Fault(refused);
        Handler.Answers.Enqueue(fault);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync("a/", default, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task PutAsync_ResponseEnded_IsUnknown()
    {
        var server = CreateServer();
        var ended = new HttpRequestException(HttpRequestError.ResponseEnded, "ended");
        var fault = Fault(ended);
        Handler.Answers.Enqueue(fault);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync("a/", default, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task PutAsync_Timeout_IsUnknownWithACancellationInner()
    {
        var settings = new ConsulSettings(Address, "p/")
        {
            RequestTimeout = TimeSpan.FromMilliseconds(50),
        };
        var server = CreateServer(settings);
        Handler.Answers.Enqueue(async cancellationToken =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync("a/", default, TestContext.Current.CancellationToken).AsTask()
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
            server.PutAsync("a/", default, source.Token).AsTask()
        );
    }

    [Fact]
    public async Task PutAsync_HtmlBody_IsUnknownUnavailable()
    {
        var server = CreateServer();
        var html = Respond(HttpStatusCode.OK, "<html>");
        Handler.Answers.Enqueue(html);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync("a/", default, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task PutAsync_IndexThatIsNotANumber_IsUnknownUnavailable()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, "true", "x");
        Handler.Answers.Enqueue(ok);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync("a/", default, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task PutAsync_UndeclaredBodyOverMaxResponseBytes_IsUnknownLimitExceeded()
    {
        var settings = new ConsulSettings(Address, "p/") { MaxResponseBytes = 1_024 };
        var server = CreateServer(settings);
        var body = new byte[2_000];
        var content = new StubContent(body, declaredLength: null);
        var answer = RespondWith(content);
        Handler.Answers.Enqueue(answer);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync("a/", default, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.True(exception.OutcomeUnknown);
    }

    #endregion

    #region DeleteAsync Tests

    [Fact]
    public async Task DeleteAsync_Key_SendsADeleteAndReadsItsAnswer()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, "true");
        Handler.Answers.Enqueue(ok);

        var deleted = await server.DeleteAsync("a/", TestContext.Current.CancellationToken);

        Assert.True(deleted);
        var uri = Assert.Single(Handler.Uris);
        Assert.Equal("http://127.0.0.1:8500/v1/kv/a/?dc=dc2", uri.OriginalString);
        var method = Assert.Single(Handler.Methods);
        Assert.Equal(HttpMethod.Delete, method);
    }

    [Fact]
    public async Task DeleteAsync_InternalServerError_IsUnknown()
    {
        var server = CreateServer();
        var failed = Respond(HttpStatusCode.InternalServerError, "oops");
        Handler.Answers.Enqueue(failed);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.DeleteAsync("a/", TestContext.Current.CancellationToken).AsTask()
        );

        Assert.True(exception.OutcomeUnknown);
    }

    #endregion

    #region LeaderAsync Tests

    [Fact]
    public async Task LeaderAsync_Leader_ReadsTheAddress()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, "\"10.0.0.1:8300\"");
        Handler.Answers.Enqueue(ok);

        var leader = await server.LeaderAsync(TestContext.Current.CancellationToken);

        Assert.Equal("10.0.0.1:8300", leader);
        var uri = Assert.Single(Handler.Uris);
        Assert.Equal("http://127.0.0.1:8500/v1/status/leader?dc=dc2", uri.OriginalString);
    }

    [Fact]
    public async Task LeaderAsync_NoLeader_ReadsAnEmptyString()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, "\"\"");
        Handler.Answers.Enqueue(ok);

        var leader = await server.LeaderAsync(TestContext.Current.CancellationToken);

        Assert.Equal(string.Empty, leader);
    }

    #endregion

    #region PeersAsync Tests

    [Fact]
    public async Task PeersAsync_Peers_ReadsTheAddresses()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, """["10.0.0.1:8300","10.0.0.2:8300"]""");
        Handler.Answers.Enqueue(ok);

        var peers = await server.PeersAsync(TestContext.Current.CancellationToken);

        ImmutableArray<string> expected = ["10.0.0.1:8300", "10.0.0.2:8300"];
        Assert.Equal(expected, peers);
        var uri = Assert.Single(Handler.Uris);
        Assert.Equal("http://127.0.0.1:8500/v1/status/peers?dc=dc2", uri.OriginalString);
    }

    #endregion

    #region VersionAsync Tests

    [Fact]
    public async Task VersionAsync_Version_ReadsTheVersionAndNamesNoDatacenter()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, """{"HumanVersion":"2.1.1","FIPS":""}""");
        Handler.Answers.Enqueue(ok);

        var version = await server.VersionAsync(TestContext.Current.CancellationToken);

        Assert.Equal("2.1.1", version.HumanVersion);
        var uri = Assert.Single(Handler.Uris);
        Assert.Equal("http://127.0.0.1:8500/v1/agent/version", uri.OriginalString);
        Assert.Equal<string?>(["t"], Handler.Tokens);
    }

    #endregion

    #region ClientTimeoutTooShort Tests

    [Fact]
    public void ClientTimeoutTooShort_InfiniteTimeout_IsFalse()
    {
        var server = CreateServer();

        Assert.False(server.ClientTimeoutTooShort);
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(63, true)]
    [InlineData(64, false)]
    public void ClientTimeoutTooShort_Timeout_IsTrueAtMostTheBlockingTimeout(
        int seconds,
        bool tooShort
    )
    {
        var client = new HttpClient(Handler) { Timeout = TimeSpan.FromSeconds(seconds) };
        var transport = ConsulTransport.FromHostClient(client);
        var server = new ConsulServer(transport, DefaultSettings);
        Scope.Own(transport);
        Scope.Own(client);

        Assert.Equal(tooShort, server.ClientTimeoutTooShort);
    }

    #endregion

    private sealed class StubHandler : HttpMessageHandler
    {
        public Queue<Func<CancellationToken, Task<HttpResponseMessage>>> Answers { get; } = [];

        public List<HttpMethod> Methods { get; } = [];

        public List<Uri> Uris { get; } = [];

        public List<byte[]> Bodies { get; } = [];

        public List<string?> ContentTypes { get; } = [];

        public List<string?> Tokens { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            var uri = request.RequestUri
                ?? throw new InvalidOperationException("The request has no URI.");
            Methods.Add(request.Method);
            Uris.Add(uri);

            if (request.Content is { } content)
            {
                var body = await content.ReadAsByteArrayAsync(cancellationToken);
                Bodies.Add(body);
                var contentType = content.Headers.ContentType?.ToString();
                ContentTypes.Add(contentType);
            }

            var token = request.Headers.TryGetValues(ConsulServer.TokenHeader, out var values)
                ? Assert.Single(values)
                : null;
            Tokens.Add(token);

            if (!Answers.TryDequeue(out var answer))
            {
                throw new InvalidOperationException("The test queued no answer for this request.");
            }

            return await answer(cancellationToken);
        }
    }

    private sealed class StubContent(byte[] body, long? declaredLength) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(body).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = declaredLength ?? 0;
            return declaredLength is not null;
        }
    }
}
