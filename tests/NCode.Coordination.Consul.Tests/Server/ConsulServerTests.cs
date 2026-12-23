// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Net;
using System.Text;
using System.Text.Json;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Server.Tests;

public sealed class ConsulServerTests : IDisposable
{
    // The header names are written out, not read from ConsulServer, so a wrong name there fails these tests.
    private const string IndexHeader = "X-Consul-Index";

    private const string TokenHeader = "X-Consul-Token";

    private const string SessionId = "6f1f7ba0-2b1e-4d57-9a8c-0c2b1d9e4a11";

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
                response.Headers.Add(IndexHeader, index);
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

    private static byte[] CreateEntryBody(int length)
    {
        // An answer of exactly length bytes: one entry whose key fills what the JSON around it leaves.
        var key = new string('a', length - 12);
        var json = "[{\"Key\":\"" + key + "\"}]";
        return Encoding.UTF8.GetBytes(json);
    }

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
    public async Task ReadAsync_NullPath_ThrowsArgumentNullExceptionAndSendsNothing()
    {
        var server = CreateServer();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            server.ReadAsync(null!, default, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("path", exception.ParamName);
        Assert.Empty(Handler.Uris);
    }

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

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            server.ReadAsync("a/", read, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("read", exception.ParamName);
        Assert.Empty(Handler.Uris);
    }

    [Fact]
    public async Task ReadAsync_BlockingRead_IsGivenTheBlockingTimeout()
    {
        var settings = new ConsulSettings(Address, "p/")
        {
            RequestTimeout = TimeSpan.FromMilliseconds(50),
            BlockingWait = TimeSpan.FromHours(1),
        };
        var server = CreateServer(settings);
        var ok = Respond(HttpStatusCode.OK, "[]");
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Handler.Answers.Enqueue(async cancellationToken =>
        {
            await gate.Task.WaitAsync(cancellationToken);
            return await ok(cancellationToken);
        });
        Handler.Answers.Enqueue(async cancellationToken =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var blocking = new ConsulRead { WaitIndex = 1 };
        var limit = TimeSpan.FromSeconds(10);

        var pending = server.ReadAsync("a/", blocking, TestContext.Current.CancellationToken);
        // A read that does not block, sent after the blocking one, ends at RequestTimeout, so the blocking read's
        // own RequestTimeout has passed too when the gate opens.
        var timedOut = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.ReadAsync("a/", default, TestContext.Current.CancellationToken).AsTask()
        );
        gate.SetResult();
        var result = await pending.AsTask().WaitAsync(limit, TestContext.Current.CancellationToken);

        Assert.Equal(CoordinationErrorCodes.Unavailable, timedOut.Code);
        Assert.False(timedOut.OutcomeUnknown);
        Assert.IsAssignableFrom<OperationCanceledException>(timedOut.InnerException);
        Assert.Empty(result.Entries);
    }

    [Fact]
    public async Task ReadAsync_Timeout_IsKnownUnavailable()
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
            server.ReadAsync("a/", default, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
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
    public async Task ReadAsync_ConnectionError_IsKnownUnavailable()
    {
        var server = CreateServer();
        var refused = new HttpRequestException(HttpRequestError.ConnectionError, "refused");
        var fault = Fault(refused);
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
        const string expected =
            ConsulFailures.FailedPrefix
            + "the answer is longer than the 1024 bytes that MaxResponseBytes allows.";
        Assert.Equal(expected, exception.Message);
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReadAsync_BodyOfMaxResponseBytes_IsReadWhole(bool declared)
    {
        var settings = new ConsulSettings(Address, "p/") { MaxResponseBytes = 1_024 };
        var server = CreateServer(settings);
        var body = CreateEntryBody(1_024);
        long? declaredLength = declared ? body.Length : null;
        var content = new StubContent(body, declaredLength);
        var answer = RespondWith(content);
        Handler.Answers.Enqueue(answer);

        var result = await server.ReadAsync("a/", default, TestContext.Current.CancellationToken);

        var entry = Assert.Single(result.Entries);
        Assert.NotNull(entry.Key);
        Assert.Equal(1_012, entry.Key.Length);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReadAsync_BodyOneByteOverMaxResponseBytes_IsKnownLimitExceeded(bool declared)
    {
        var settings = new ConsulSettings(Address, "p/") { MaxResponseBytes = 1_024 };
        var server = CreateServer(settings);
        var body = CreateEntryBody(1_025);
        long? declaredLength = declared ? body.Length : null;
        var content = new StubContent(body, declaredLength);
        var answer = RespondWith(content);
        Handler.Answers.Enqueue(answer);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.ReadAsync("a/", default, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Contains("longer than the 1024 bytes", exception.Message);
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
    public async Task KeysAsync_NullPrefix_ThrowsArgumentNullExceptionAndSendsNothing()
    {
        var server = CreateServer();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            server.KeysAsync(null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("prefix", exception.ParamName);
        Assert.Empty(Handler.Uris);
    }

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
        Assert.Equal<string>(expected, keys);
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
    public async Task PutAsync_NullPath_ThrowsArgumentNullExceptionAndSendsNothing()
    {
        var server = CreateServer();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            server.PutAsync(null!, default, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("path", exception.ParamName);
        Assert.Empty(Handler.Uris);
    }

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
        const string expected =
            ConsulFailures.FailedPrefix
            + "the request carries 524289 bytes, more than the 524288 that Consul accepts.";
        Assert.Equal(expected, exception.Message);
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
    public async Task DeleteAsync_NullPath_ThrowsArgumentNullExceptionAndSendsNothing()
    {
        var server = CreateServer();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            server.DeleteAsync(null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("path", exception.ParamName);
        Assert.Empty(Handler.Uris);
    }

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
        Assert.Equal<string>(expected, peers);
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

    #region ClientTimeoutTooShort Property Tests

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

    #region TransactAsync Tests

    [Fact]
    public async Task TransactAsync_NullOperations_ThrowsArgumentNullExceptionAndSendsNothing()
    {
        var server = CreateServer();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            server.TransactAsync(null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("operations", exception.ParamName);
        Assert.Empty(Handler.Uris);
    }

    [Fact]
    public async Task TransactAsync_NoOperation_ThrowsArgumentException()
    {
        var server = CreateServer();
        List<ConsulTxnKv> operations = [];

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            server.TransactAsync(operations, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("operations", exception.ParamName);
        Assert.Empty(Handler.Uris);
    }

    [Fact]
    public async Task TransactAsync_SixtyFiveOperations_ThrowsLimitExceededAndSendsNothing()
    {
        var server = CreateServer();
        var operations = new List<ConsulTxnKv>(65);
        for (var i = 0; i < 65; i++)
        {
            var operation = new ConsulTxnKv { Verb = ConsulTxnKv.Verbs.Delete, Key = "a/" };
            operations.Add(operation);
        }

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.TransactAsync(operations, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        const string expected =
            ConsulFailures.FailedPrefix
            + "the transaction holds 65 operations, more than the 64 that Consul accepts.";
        Assert.Equal(expected, exception.Message);
        Assert.Empty(Handler.Uris);
    }

    [Fact]
    public async Task TransactAsync_SixtyFourOperations_SendsThemInOneRequest()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, """{"Results":[],"Errors":null}""");
        Handler.Answers.Enqueue(ok);
        var operations = new List<ConsulTxnKv>(64);
        for (var i = 0; i < 64; i++)
        {
            var operation = new ConsulTxnKv { Verb = ConsulTxnKv.Verbs.Get, Key = "a/" };
            operations.Add(operation);
        }

        var outcome = await server.TransactAsync(operations, TestContext.Current.CancellationToken);

        Assert.True(outcome.Applied);
        var body = Assert.Single(Handler.Bodies);
        var info = ConsulJsonContext.Default.ConsulTxnOperationArray;
        var sent = JsonSerializer.Deserialize(body, info);
        Assert.NotNull(sent);
        Assert.Equal(64, sent.Length);
    }

    [Fact]
    public async Task TransactAsync_Write_SendsTheOperationsAndReadsTheResult()
    {
        var server = CreateServer();
        const string json = """{"Results":[{"KV":{"Key":"a/","ModifyIndex":9}}],"Errors":null}""";
        var ok = Respond(HttpStatusCode.OK, json);
        Handler.Answers.Enqueue(ok);
        List<ConsulTxnKv> operations =
        [
            new() { Verb = ConsulTxnKv.Verbs.CheckNotExists, Key = "a/" },
            new()
            {
                Verb = ConsulTxnKv.Verbs.Set,
                Key = "a/",
                Value = [1, 2],
            },
        ];

        var outcome = await server.TransactAsync(operations, TestContext.Current.CancellationToken);

        Assert.True(outcome.Applied);
        var result = Assert.Single(outcome.Results);
        Assert.Equal("a/", result.Key);
        Assert.Equal(9UL, result.ModifyIndex);
        Assert.Empty(outcome.Errors);
        var uri = Assert.Single(Handler.Uris);
        Assert.Equal("http://127.0.0.1:8500/v1/txn?dc=dc2", uri.OriginalString);
        var method = Assert.Single(Handler.Methods);
        Assert.Equal(HttpMethod.Put, method);
        var body = Assert.Single(Handler.Bodies);
        var text = Encoding.UTF8.GetString(body);
        const string expected =
            """[{"KV":{"Verb":"check-not-exists","Key":"a/"}},{"KV":{"Verb":"set","Key":"a/","Value":"AQI="}}]""";
        Assert.Equal(expected, text);
        var contentType = Assert.Single(Handler.ContentTypes);
        Assert.StartsWith("application/json", contentType);
    }

    [Fact]
    public async Task TransactAsync_Get_SendsAConsistentReadThatIsNotAWrite()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, """{"Results":[{"KV":{"Key":"a/"}}],"Errors":null}""");
        Handler.Answers.Enqueue(ok);
        List<ConsulTxnKv> operations = [new() { Verb = ConsulTxnKv.Verbs.Get, Key = "a/" }];

        var outcome = await server.TransactAsync(operations, TestContext.Current.CancellationToken);

        Assert.True(outcome.Applied);
        var uri = Assert.Single(Handler.Uris);
        Assert.Equal("http://127.0.0.1:8500/v1/txn?consistent&dc=dc2", uri.OriginalString);
    }

    [Fact]
    public async Task TransactAsync_ReadOnlyWithoutAnswer_IsKnown()
    {
        var server = CreateServer();
        var ended = new HttpRequestException(HttpRequestError.ResponseEnded, "ended");
        var fault = Fault(ended);
        Handler.Answers.Enqueue(fault);
        List<ConsulTxnKv> operations = [new() { Verb = ConsulTxnKv.Verbs.Get, Key = "a/" }];

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.TransactAsync(operations, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task TransactAsync_Conflict_IsNotAppliedAndReadsTheErrors()
    {
        var server = CreateServer();
        const string json = """{"Results":null,"Errors":[{"OpIndex":1,"What":"key exists"}]}""";
        var conflict = Respond(HttpStatusCode.Conflict, json);
        Handler.Answers.Enqueue(conflict);
        List<ConsulTxnKv> operations =
        [
            new() { Verb = ConsulTxnKv.Verbs.CheckNotExists, Key = "a/" },
            new() { Verb = ConsulTxnKv.Verbs.CheckNotExists, Key = "b/" },
        ];

        var outcome = await server.TransactAsync(operations, TestContext.Current.CancellationToken);

        Assert.False(outcome.Applied);
        Assert.Empty(outcome.Results);
        var error = Assert.Single(outcome.Errors);
        Assert.Equal(1, error.OpIndex);
        Assert.Equal("key exists", error.What);
    }

    [Fact]
    public async Task TransactAsync_ConflictWithoutErrors_IsUnknownUnavailable()
    {
        var server = CreateServer();
        var conflict = Respond(HttpStatusCode.Conflict, """{"Errors":null}""");
        Handler.Answers.Enqueue(conflict);
        List<ConsulTxnKv> operations = [new() { Verb = ConsulTxnKv.Verbs.Delete, Key = "a/" }];

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.TransactAsync(operations, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task TransactAsync_InternalServerErrorToAWrite_IsUnknown()
    {
        var server = CreateServer();
        var failed = Respond(HttpStatusCode.InternalServerError, "oops");
        Handler.Answers.Enqueue(failed);
        List<ConsulTxnKv> operations = [new() { Verb = ConsulTxnKv.Verbs.Delete, Key = "a/" }];

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.TransactAsync(operations, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
    }

    [Fact]
    public async Task TransactAsync_BodyOverMaxBodyBytes_ThrowsLimitExceededAndSendsNothing()
    {
        var server = CreateServer();
        var operations = new List<ConsulTxnKv>(ConsulServer.MaxOperations);
        for (var i = 0; i < ConsulServer.MaxOperations; i++)
        {
            var operation = new ConsulTxnKv
            {
                Verb = ConsulTxnKv.Verbs.Set,
                Key = "a/",
                Value = new byte[8_200],
            };
            operations.Add(operation);
        }

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.TransactAsync(operations, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Empty(Handler.Uris);
    }

    #endregion

    #region CreateSessionAsync Tests

    [Fact]
    public async Task CreateSessionAsync_NullCreate_ThrowsArgumentNullExceptionAndSendsNothing()
    {
        var server = CreateServer();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            server.CreateSessionAsync(null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("create", exception.ParamName);
        Assert.Empty(Handler.Uris);
    }

    [Fact]
    public async Task CreateSessionAsync_Session_SendsItAndReadsTheId()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, "{\"ID\":\"" + SessionId + "\"}");
        Handler.Answers.Enqueue(ok);
        var create = new ConsulSessionCreateRequest
        {
            Name = "n",
            Behavior = "delete",
            Ttl = "30s",
        };

        var created = await server.CreateSessionAsync(
            create,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(SessionId, created);
        var uri = Assert.Single(Handler.Uris);
        Assert.Equal("http://127.0.0.1:8500/v1/session/create?dc=dc2", uri.OriginalString);
        var method = Assert.Single(Handler.Methods);
        Assert.Equal(HttpMethod.Put, method);
        var body = Assert.Single(Handler.Bodies);
        var text = Encoding.UTF8.GetString(body);
        Assert.Equal("""{"Name":"n","Behavior":"delete","TTL":"30s"}""", text);
    }

    [Fact]
    public async Task CreateSessionAsync_AnswerWithoutAnId_IsUnknownUnavailable()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, "{}");
        Handler.Answers.Enqueue(ok);
        var create = new ConsulSessionCreateRequest();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.CreateSessionAsync(create, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
    }

    #endregion

    #region RenewSessionAsync Tests

    [Fact]
    public async Task RenewSessionAsync_NullId_ThrowsArgumentNullExceptionAndSendsNothing()
    {
        var server = CreateServer();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            server.RenewSessionAsync(null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("id", exception.ParamName);
        Assert.Empty(Handler.Uris);
    }

    [Fact]
    public async Task RenewSessionAsync_Session_SendsAPutAndReadsTheFirstSession()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, "[{\"ID\":\"" + SessionId + "\",\"TTL\":\"30s\"}]");
        Handler.Answers.Enqueue(ok);

        var session = await server.RenewSessionAsync(
            SessionId,
            TestContext.Current.CancellationToken
        );

        Assert.NotNull(session);
        Assert.Equal(SessionId, session.Id);
        Assert.Equal("30s", session.Ttl);
        var uri = Assert.Single(Handler.Uris);
        Assert.Equal(
            "http://127.0.0.1:8500/v1/session/renew/" + SessionId + "?dc=dc2",
            uri.OriginalString
        );
        var method = Assert.Single(Handler.Methods);
        Assert.Equal(HttpMethod.Put, method);
    }

    [Fact]
    public async Task RenewSessionAsync_NotFound_ReadsNull()
    {
        var server = CreateServer();
        var notFound = Respond(HttpStatusCode.NotFound, "Session id not found");
        Handler.Answers.Enqueue(notFound);

        var session = await server.RenewSessionAsync(
            SessionId,
            TestContext.Current.CancellationToken
        );

        Assert.Null(session);
    }

    [Fact]
    public async Task RenewSessionAsync_IdThatIsNotAGuid_ThrowsArgumentExceptionAndSendsNothing()
    {
        var server = CreateServer();

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            server.RenewSessionAsync("../x", TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("id", exception.ParamName);
        Assert.Empty(Handler.Uris);
    }

    #endregion

    #region DestroySessionAsync Tests

    [Fact]
    public async Task DestroySessionAsync_NullId_ThrowsArgumentNullExceptionAndSendsNothing()
    {
        var server = CreateServer();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            server.DestroySessionAsync(null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("id", exception.ParamName);
        Assert.Empty(Handler.Uris);
    }

    [Fact]
    public async Task DestroySessionAsync_Session_SendsAPutAndReadsItsAnswer()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, "true");
        Handler.Answers.Enqueue(ok);

        var destroyed = await server.DestroySessionAsync(
            SessionId,
            TestContext.Current.CancellationToken
        );

        Assert.True(destroyed);
        var uri = Assert.Single(Handler.Uris);
        Assert.Equal(
            "http://127.0.0.1:8500/v1/session/destroy/" + SessionId + "?dc=dc2",
            uri.OriginalString
        );
        var method = Assert.Single(Handler.Methods);
        Assert.Equal(HttpMethod.Put, method);
    }

    [Fact]
    public async Task DestroySessionAsync_IdThatIsNotAGuid_ThrowsArgumentExceptionAndSendsNothing()
    {
        var server = CreateServer();

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            server.DestroySessionAsync("../x", TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("id", exception.ParamName);
        Assert.Empty(Handler.Uris);
    }

    #endregion

    #region ReadSessionAsync Tests

    [Fact]
    public async Task ReadSessionAsync_NullId_ThrowsArgumentNullExceptionAndSendsNothing()
    {
        var server = CreateServer();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            server.ReadSessionAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("id", exception.ParamName);
        Assert.Empty(Handler.Uris);
    }

    [Fact]
    public async Task ReadSessionAsync_EmptyArray_ReadsNullAndTheIndex()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, "[]", "12");
        Handler.Answers.Enqueue(ok);

        var read = await server.ReadSessionAsync(
            SessionId,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Null(read.Session);
        Assert.Equal(12UL, read.Index);
        var uri = Assert.Single(Handler.Uris);
        Assert.Equal(
            "http://127.0.0.1:8500/v1/session/info/" + SessionId + "?dc=dc2",
            uri.OriginalString
        );
        var method = Assert.Single(Handler.Methods);
        Assert.Equal(HttpMethod.Get, method);
    }

    [Fact]
    public async Task ReadSessionAsync_WaitIndex_SendsABlockingQueryAndReadsTheSession()
    {
        var server = CreateServer();
        var ok = Respond(HttpStatusCode.OK, "[{\"ID\":\"" + SessionId + "\"}]", "13");
        Handler.Answers.Enqueue(ok);

        var read = await server.ReadSessionAsync(
            SessionId,
            0,
            TestContext.Current.CancellationToken
        );

        Assert.NotNull(read.Session);
        Assert.Equal(SessionId, read.Session.Id);
        Assert.Equal(13UL, read.Index);
        var uri = Assert.Single(Handler.Uris);
        Assert.Equal(
            "http://127.0.0.1:8500/v1/session/info/" + SessionId + "?index=1&wait=50000ms&dc=dc2",
            uri.OriginalString
        );
    }

    [Fact]
    public async Task ReadSessionAsync_IdThatIsNotAGuid_ThrowsArgumentExceptionAndSendsNothing()
    {
        var server = CreateServer();

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            server.ReadSessionAsync("../x", null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("id", exception.ParamName);
        Assert.Empty(Handler.Uris);
    }

    #endregion

    #region IndexHeader Property Tests

    [Fact]
    public void IndexHeader_Always_IsTheHeaderConsulAnswersItsIndexIn()
    {
        var header = ConsulServer.IndexHeader;

        Assert.Equal(IndexHeader, header);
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

            var token = request.Headers.TryGetValues(TokenHeader, out var values)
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
