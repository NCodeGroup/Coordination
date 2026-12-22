// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Buffers;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// The seam between the provider and etcd's JSON gateway: builds every request, picks the endpoint, authenticates the
/// user and classifies every failure.
/// </summary>
/// <param name="transport">The transport whose client sends the requests, which this class never disposes.</param>
/// <param name="settings">The settings, whose endpoints, timeout and size limit every request uses.</param>
/// <param name="credentials">The user the provider authenticates with, or null when etcd needs none.</param>
// ADR-1047 rules 3 to 7 and ADR-1048 rule 3.
internal sealed class EtcdServer(
    EtcdTransport transport,
    EtcdSettings settings,
    EtcdCredentials? credentials
) : IDisposable
{
    /// <summary>
    /// The start of the message of the failure for a user that etcd refused to authenticate.
    /// </summary>
    public const string AuthenticationRefusedPrefix =
        "The etcd server refused to authenticate the provider's user: ";

    /// <summary>
    /// The most bytes that the seam reads of the answer to an authentication, which holds the token.
    /// </summary>
    public const int AuthenticationAnswerBytes = 16_384;

    /// <summary>
    /// The most bytes that the first read of an answer asks room for, before any byte of the answer arrives.
    /// </summary>
    public const int FirstReadBytes = 16_384;

    /// <summary>
    /// The media type of the body of every request.
    /// </summary>
    private const string JsonMediaType = "application/json";

    /// <summary>
    /// The name of the header that carries the token.
    /// </summary>
    private const string AuthorizationHeader = "Authorization";

    /// <summary>
    /// The token that the requests send, or null before the first authentication.
    /// </summary>
    /// <remarks>
    /// The token stays a string, which can't be zeroed, for the provider's lifetime: each request sends it as the
    /// value of its Authorization header, which takes a string.
    /// </remarks>
    // ADR-0156 rules 6 and 7 keep a secret out of a string and a field; the request's headers take the token only as
    // a string, so it is kept as one, and only the answer it is read from is zeroed.
    private string? token;

    /// <summary>
    /// The index in the settings' endpoints of the endpoint that the next request goes to.
    /// </summary>
    private int endpointIndex;

    /// <summary>
    /// Gets the settings.
    /// </summary>
    public EtcdSettings Settings { get; } = settings;

    /// <summary>
    /// Gets a value indicating whether the seam authenticates a user.
    /// </summary>
    public bool HasUser => Credentials is not null;

    /// <summary>
    /// Gets a value indicating whether the client that sends the requests has a timeout of its own, which would end a
    /// request apart from the time that the seam gives it.
    /// </summary>
    public bool ClientHasTimeout => Transport.Client.Timeout != Timeout.InfiniteTimeSpan;

    /// <summary>
    /// Gets the transport whose client sends the requests.
    /// </summary>
    private EtcdTransport Transport { get; } = transport;

    /// <summary>
    /// Gets the user that the seam authenticates with, or null when etcd needs none.
    /// </summary>
    private EtcdCredentials? Credentials { get; } = credentials;

    /// <summary>
    /// Gets a value indicating whether the endpoints keep the TLS rule, so that requests may go out.
    /// </summary>
    private bool IsAllowed { get; } =
        EtcdEndpoints.IsAllowed(settings.Endpoints, settings.AllowUnencryptedConnections);

    /// <summary>
    /// Gets the gate that lets one request at a time authenticate the user.
    /// </summary>
    private SemaphoreSlim Gate { get; } = new(1, 1);

    /// <summary>
    /// Disposes the gate that serializes the authentication, but not the transport.
    /// </summary>
    public void Dispose()
    {
        Gate.Dispose();
    }

    /// <summary>
    /// Reads a key or a range of keys.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The answer of etcd.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public ValueTask<EtcdRangeResponse> RangeAsync(
        EtcdRangeRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        return SendAsync(EtcdOperations.Range, request, cancellationToken);
    }

    /// <summary>
    /// Reads a key or a range of keys from one endpoint, such as the member that a watch's stream reads from.
    /// </summary>
    /// <param name="endpoint">The index in the settings' endpoints of the endpoint to read from.</param>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The answer of etcd.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The index names no endpoint.</exception>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public ValueTask<EtcdRangeResponse> RangeAtAsync(
        int endpoint,
        EtcdRangeRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(endpoint);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(endpoint, Settings.Endpoints.Length);
        ArgumentNullException.ThrowIfNull(request);

        return SendAsync(EtcdOperations.Range, request, cancellationToken, endpoint);
    }

    /// <summary>
    /// Reads whether a key is absent, with a range that returns only the count of its keys.
    /// </summary>
    /// <param name="name">The etcd key.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>True when etcd holds no key of the name.</returns>
    /// <exception cref="ArgumentNullException">The name is null.</exception>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public async ValueTask<bool> IsAbsentAsync(byte[] name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);

        var request = new EtcdRangeRequest { Key = name, CountOnly = true };
        var response = await RangeAsync(request, cancellationToken).ConfigureAwait(false);

        return response.Count == 0;
    }

    /// <summary>
    /// Writes a key.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The answer of etcd.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    /// <exception cref="CoordinationException">The request failed.</exception>
    /// <exception cref="EtcdLeaseNotFoundException">Etcd answered 404 to a write that names a lease.</exception>
    public ValueTask<EtcdPutResponse> PutAsync(
        EtcdPutRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        return SendAsync(EtcdOperations.Put, request, cancellationToken);
    }

    /// <summary>
    /// Deletes a key or a range of keys.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The answer of etcd.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public ValueTask<EtcdDeleteRangeResponse> DeleteRangeAsync(
        EtcdDeleteRangeRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        return SendAsync(EtcdOperations.DeleteRange, request, cancellationToken);
    }

    /// <summary>
    /// Runs a transaction.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The answer of etcd.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    /// <exception cref="CoordinationException">The request failed.</exception>
    /// <exception cref="EtcdLeaseNotFoundException">Etcd answered 404 to a write that names a lease.</exception>
    public ValueTask<EtcdTxnResponse> TxnAsync(
        EtcdTxnRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        return SendAsync(EtcdOperations.Txn, request, cancellationToken);
    }

    /// <summary>
    /// Runs a transaction that puts keys with a session's lease, and reads etcd's answer that the lease is gone as the
    /// session's end.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The answer of etcd, or null when etcd answered that the session's lease is gone.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public async ValueTask<EtcdTxnResponse?> TxnBoundAsync(
        EtcdTxnRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        try
        {
            return await TxnAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (EtcdLeaseNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Runs a transaction that only reads: its branches hold ranges and no write.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The answer of etcd.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public ValueTask<EtcdTxnResponse> ReadTxnAsync(
        EtcdTxnRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        return SendAsync(EtcdOperations.ReadTxn, request, cancellationToken);
    }

    /// <summary>
    /// Grants a lease.
    /// </summary>
    /// <param name="seconds">The time to live to ask for, in seconds.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The answer of etcd, with the ID and the granted time to live.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public ValueTask<EtcdLeaseResponse> LeaseGrantAsync(
        long seconds,
        CancellationToken cancellationToken
    )
    {
        var lease = new EtcdLeaseRequest { Ttl = seconds };
        return SendAsync(EtcdOperations.LeaseGrant, lease, cancellationToken);
    }

    /// <summary>
    /// Revokes a lease, which deletes the keys attached to it.
    /// </summary>
    /// <param name="id">The ID of the lease.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The answer of etcd.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    /// <exception cref="EtcdLeaseNotFoundException">Etcd answered 404, so the lease is gone.</exception>
    public ValueTask<EtcdLeaseResponse> LeaseRevokeAsync(
        long id,
        CancellationToken cancellationToken
    )
    {
        var lease = new EtcdLeaseRequest { Id = id };
        return SendAsync(EtcdOperations.LeaseRevoke, lease, cancellationToken);
    }

    /// <summary>
    /// Renews a lease once.
    /// </summary>
    /// <param name="id">The ID of the lease.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The result of etcd, whose time to live is absent or negative for a lease that is gone.</returns>
    /// <exception cref="CoordinationException">The request failed, or etcd answered with no result.</exception>
    /// <exception cref="EtcdLeaseNotFoundException">Etcd answered 404.</exception>
    public async ValueTask<EtcdLeaseResponse> LeaseKeepAliveAsync(
        long id,
        CancellationToken cancellationToken
    )
    {
        var lease = new EtcdLeaseRequest { Id = id };
        var response = await SendAsync(EtcdOperations.LeaseKeepAlive, lease, cancellationToken)
            .ConfigureAwait(false);

        if (response.Result is { } result)
        {
            return result;
        }

        var noResult = new JsonException("The etcd server answered the keep-alive with no result.");
        throw EtcdFailures.Lost(noResult, true);
    }

    /// <summary>
    /// Reads the time to live of a lease.
    /// </summary>
    /// <param name="id">The ID of the lease.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The answer of etcd, whose time to live is -1 for a lease that is gone.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    /// <exception cref="EtcdLeaseNotFoundException">Etcd answered 404.</exception>
    public ValueTask<EtcdLeaseResponse> LeaseTimeToLiveAsync(
        long id,
        CancellationToken cancellationToken
    )
    {
        var lease = new EtcdLeaseRequest { Id = id };
        return SendAsync(EtcdOperations.LeaseTimeToLive, lease, cancellationToken);
    }

    /// <summary>
    /// Reads the status of the member at the current endpoint.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The answer of etcd.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public ValueTask<EtcdStatusResponse> StatusAsync(CancellationToken cancellationToken)
    {
        var status = new EtcdStatusRequest();
        return SendAsync(EtcdOperations.Status, status, cancellationToken);
    }

    /// <summary>
    /// Reads the members of the cluster, linearizably.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The answer of etcd.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public ValueTask<EtcdMemberListResponse> MemberListAsync(CancellationToken cancellationToken)
    {
        var members = new EtcdMemberListRequest { Linearizable = true };
        return SendAsync(EtcdOperations.MemberList, members, cancellationToken);
    }

    /// <summary>
    /// Opens a watch stream on the current endpoint.
    /// </summary>
    /// <remarks>
    /// The request's timeout bounds the wait for the answer's status; the stream then stays open, with no timeout, until
    /// its connection is disposed. etcd answers a watch it refuses, such as one with a token it no longer accepts, with
    /// a response that ends the watch, which the caller reads from the stream.
    /// </remarks>
    /// <param name="request">The request that creates the watch.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The open stream, which the caller disposes.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    /// <exception cref="CoordinationException">
    /// The request failed, or etcd answered with a status other than 200; a watch writes nothing, so the outcome is
    /// known.
    /// </exception>
    // ADR-1047 rules 3 and 7, and ADR-1051 rule 2.
    public async ValueTask<EtcdWatchConnection> OpenWatchAsync(
        EtcdWatchCreateRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAllowed();

        var watch = new EtcdWatchRequest { CreateRequest = request };
        var body = JsonSerializer.SerializeToUtf8Bytes(
            watch,
            EtcdJsonContext.Default.EtcdWatchRequest
        );

        string? sent = null;
        if (Credentials is not null)
        {
            sent = Volatile.Read(ref token);
            if (sent is null)
            {
                sent = await RenewTokenAsync(stale: null, cancellationToken).ConfigureAwait(false);
            }
        }

        var index = Volatile.Read(ref endpointIndex);
        var uri = new Uri(Settings.Endpoints[index], EtcdOperations.WatchPath);
        using var content = new ByteArrayContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue(JsonMediaType);
        using var message = new HttpRequestMessage(HttpMethod.Post, uri) { Content = content };
        if (sent is not null)
        {
            message.Headers.TryAddWithoutValidation(AuthorizationHeader, sent);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Settings.RequestTimeout);

        HttpResponseMessage response;
        try
        {
            response = await Transport
                .Client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException exception)
            when (!cancellationToken.IsCancellationRequested)
        {
            MoveToNextEndpoint(index);
            throw EtcdFailures.Lost(exception, false);
        }
        catch (IOException exception)
        {
            MoveToNextEndpoint(index);
            throw EtcdFailures.Lost(exception, false);
        }
        catch (HttpRequestException exception)
        {
            MoveToNextEndpoint(index);
            throw EtcdFailures.IsNotSent(exception)
                ? EtcdFailures.NotSent(exception)
                : EtcdFailures.Lost(exception, false);
        }

        var opened = false;
        try
        {
            var status = response.StatusCode;
            if (status != HttpStatusCode.OK)
            {
                using var answer = new EtcdPooledBuffer();
                var fits = await ReadBodyAsync(
                        response.Content,
                        answer,
                        FirstReadBytes,
                        timeout.Token
                    )
                    .ConfigureAwait(false);
                if (!KeepsEndpoint(status, false))
                {
                    MoveToNextEndpoint(index);
                }

                var errorBody = fits ? answer.WrittenMemory.Span : [];
                throw Fail(status, errorBody, false, false);
            }

            var stream = await response
                .Content.ReadAsStreamAsync(timeout.Token)
                .ConfigureAwait(false);
            var connection = new EtcdWatchConnection(
                response,
                stream,
                index,
                Settings.MaxResponseBytes
            );
            opened = true;
            return connection;
        }
        catch (OperationCanceledException exception)
            when (!cancellationToken.IsCancellationRequested)
        {
            MoveToNextEndpoint(index);
            throw EtcdFailures.Lost(exception, false);
        }
        catch (IOException exception)
        {
            MoveToNextEndpoint(index);
            throw EtcdFailures.Lost(exception, false);
        }
        finally
        {
            if (!opened)
            {
                response.Dispose();
            }
        }
    }

    /// <summary>
    /// Authenticates the user again, and keeps the new token for the requests that follow.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>A task that completes at once when there is no user.</returns>
    /// <exception cref="CoordinationException">
    /// Etcd refused to authenticate the user, or the request failed.
    /// </exception>
    public async ValueTask AuthenticateAsync(CancellationToken cancellationToken)
    {
        if (Credentials is null)
        {
            return;
        }

        var staleToken = Volatile.Read(ref token);

        // The renewal keeps the new token for the requests that follow, so its result has no use here.
        _ = await RenewTokenAsync(staleToken, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends a request and reads its answer.
    /// </summary>
    /// <typeparam name="TRequest">The type of the request.</typeparam>
    /// <typeparam name="TResponse">The type of the answer.</typeparam>
    /// <param name="operation">The description of the request.</param>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <param name="endpoint">
    /// The index in the settings' endpoints of the endpoint to send to, or null for the current one.
    /// </param>
    /// <returns>The answer of etcd.</returns>
    private async ValueTask<TResponse> SendAsync<TRequest, TResponse>(
        EtcdOperation<TRequest, TResponse> operation,
        TRequest request,
        CancellationToken cancellationToken,
        int? endpoint = null
    )
        where TResponse : class
    {
        EnsureAllowed();

        var requestBytes = operation.Measure(request);

        if (requestBytes > Settings.MaxRequestBytes)
        {
            var carried = requestBytes.ToString(CultureInfo.InvariantCulture);
            var allowed = Settings.MaxRequestBytes.ToString(CultureInfo.InvariantCulture);
            throw new CoordinationException(
                CoordinationErrorCodes.LimitExceeded,
                false,
                EtcdFailures.FailedPrefix
                    + "the request carries "
                    + carried
                    + " bytes of keys and values, more than the "
                    + allowed
                    + " that MaxRequestBytes allows."
            );
        }

        // The body holds no secret, so it lives in an array from the shared pool until the request is answered.
        using var body = new EtcdPooledBuffer();
        // The block ends before the body is read, since disposing the writer flushes what it holds into the body.
        using (var writer = new Utf8JsonWriter(body))
        {
            JsonSerializer.Serialize(writer, request, operation.RequestInfo);
        }

        var namesLease = operation.NamesLease(request);

        string? sent = null;
        if (Credentials is not null)
        {
            sent = Volatile.Read(ref token);
            if (sent is null)
            {
                sent = await RenewTokenAsync(stale: null, cancellationToken).ConfigureAwait(false);
            }
        }

        var post = new EtcdPost(operation.Path, body.WrittenMemory, operation.Write)
        {
            Authorization = sent,
            NamesLease = namesLease,
            Endpoint = endpoint,
        };

        // The answer holds no secret either, so it is read into an array from the shared pool, which stays rented
        // until the answer is read.
        using var answer = new EtcdPooledBuffer();
        var status = await PostAsync(post, answer, cancellationToken).ConfigureAwait(false);

        if (status == HttpStatusCode.Unauthorized && Credentials is not null)
        {
            var renewed = await RenewTokenAsync(sent, cancellationToken).ConfigureAwait(false);
            var again = post with { Authorization = renewed };
            answer.ResetWrittenCount();
            status = await PostAsync(again, answer, cancellationToken).ConfigureAwait(false);
        }

        if (status == HttpStatusCode.OK)
        {
            return Deserialize(answer.WrittenMemory.Span, operation.ResponseInfo, operation.Write);
        }

        throw Fail(status, answer.WrittenMemory.Span, operation.Write, namesLease);
    }

    /// <summary>
    /// Posts a request to the current endpoint and reads its answer, which holds no secret, into a pooled buffer.
    /// </summary>
    /// <param name="post">The request.</param>
    /// <param name="answer">The pooled buffer that the answer is read into.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The status of the answer.</returns>
    /// <exception cref="CoordinationException">
    /// The request failed, or the answer declares or holds more bytes than <see cref="EtcdSettings.MaxResponseBytes"/>,
    /// or than the longest array holds.
    /// </exception>
    private async ValueTask<HttpStatusCode> PostAsync(
        EtcdPost post,
        EtcdPooledBuffer answer,
        CancellationToken cancellationToken
    )
    {
        var limit = Math.Min(Settings.MaxResponseBytes, Array.MaxLength - 1);
        var (status, fits) = await ExchangeAsync(post, answer, limit, cancellationToken)
            .ConfigureAwait(false);
        if (!fits)
        {
            throw TooLarge(post.Write, limit);
        }

        return status;
    }

    /// <summary>
    /// Posts a request whose answer holds a secret to the current endpoint, and reads the answer into a pinned buffer,
    /// which holds the longest answer the seam reads with a byte to spare.
    /// </summary>
    /// <param name="post">The request.</param>
    /// <param name="answer">The pinned buffer that the answer is read into, which its owner zeroes.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The status of the answer.</returns>
    /// <exception cref="CoordinationException">
    /// The request failed, or the answer declares or holds more bytes than the buffer reads.
    /// </exception>
    private async ValueTask<HttpStatusCode> PostForSecretAsync(
        EtcdPost post,
        EtcdSecretBuffer answer,
        CancellationToken cancellationToken
    )
    {
        var limit = answer.Capacity - 1;
        var (status, fits) = await ExchangeAsync(post, answer, limit, cancellationToken)
            .ConfigureAwait(false);
        if (!fits)
        {
            throw AuthenticationTooLarge(limit);
        }

        return status;
    }

    /// <summary>
    /// Posts a request to the current endpoint and reads its answer into a buffer, and moves the next request to the
    /// next endpoint after an answer that etcd itself didn't give.
    /// </summary>
    /// <param name="post">The request.</param>
    /// <param name="answer">The buffer that the answer is read into.</param>
    /// <param name="limit">The most bytes of the answer that the buffer takes.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>
    /// The status of the answer, and false when the answer declares or holds more than <paramref name="limit"/>
    /// bytes, of which the buffer then holds at most one byte more than the limit.
    /// </returns>
    private async ValueTask<(HttpStatusCode Status, bool Fits)> ExchangeAsync(
        EtcdPost post,
        IBufferWriter<byte> answer,
        int limit,
        CancellationToken cancellationToken
    )
    {
        var index = post.Endpoint ?? Volatile.Read(ref endpointIndex);

        using var content = new ReadOnlyMemoryContent(post.Body);
        content.Headers.ContentType = new MediaTypeHeaderValue(JsonMediaType);

        var uri = new Uri(Settings.Endpoints[index], post.Path);
        using var message = new HttpRequestMessage(HttpMethod.Post, uri) { Content = content };
        if (post.Authorization is not null)
        {
            message.Headers.TryAddWithoutValidation(AuthorizationHeader, post.Authorization);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Settings.RequestTimeout);

        HttpStatusCode status;
        bool fits;
        try
        {
            using var response = await Transport
                .Client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            status = response.StatusCode;
            fits = await ReadBodyAsync(response.Content, answer, limit, timeout.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException exception)
            when (!cancellationToken.IsCancellationRequested)
        {
            MoveToNextEndpoint(index);
            throw EtcdFailures.Lost(exception, post.Write);
        }
        catch (IOException exception)
        {
            MoveToNextEndpoint(index);
            throw EtcdFailures.Lost(exception, post.Write);
        }
        catch (HttpRequestException exception)
        {
            MoveToNextEndpoint(index);
            throw EtcdFailures.IsNotSent(exception)
                ? EtcdFailures.NotSent(exception)
                : EtcdFailures.Lost(exception, post.Write);
        }

        // An answer too long to read fails before its status counts, so it leaves the endpoint as it is.
        if (fits && !KeepsEndpoint(status, post.NamesLease))
        {
            MoveToNextEndpoint(index);
        }

        return (status, fits);
    }

    /// <summary>
    /// Reads the body of an answer into a buffer as its bytes arrive, and stops one byte past a limit.
    /// </summary>
    /// <param name="content">The body of the answer.</param>
    /// <param name="destination">The buffer that the body is read into.</param>
    /// <param name="limit">The most bytes of the body that the buffer takes.</param>
    /// <param name="cancellationToken">The token that cancels the read.</param>
    /// <returns>
    /// True when the whole body is read; false when it declares or holds more than <paramref name="limit"/> bytes.
    /// </returns>
    private static async ValueTask<bool> ReadBodyAsync(
        HttpContent content,
        IBufferWriter<byte> destination,
        int limit,
        CancellationToken cancellationToken
    )
    {
        var declared = content.Headers.ContentLength;
        if (declared > limit)
        {
            return false;
        }

        var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var disposal = stream.ConfigureAwait(false);

        // The first read asks for room for the declared body and one byte more, but for no more than FirstReadBytes,
        // so an answer that declares a long body and stalls holds a small buffer; a longer body grows the buffer as
        // its bytes arrive.
        var sizeHint = (int)Math.Min((declared ?? 0) + 1, FirstReadBytes);
        var length = 0;
        while (true)
        {
            var free = destination.GetMemory(sizeHint);
            sizeHint = 0;
            var room = limit + 1 - length;
            var target = free.Length > room ? free[..room] : free;
            var read = await stream.ReadAsync(target, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return true;
            }

            destination.Advance(read);
            length += read;
            if (length > limit)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Creates the failure of an answer longer than the settings allow.
    /// </summary>
    /// <param name="write">True when the request writes, so it may have taken effect.</param>
    /// <param name="limit">The most bytes that the seam reads of an answer.</param>
    /// <returns>A limit-exceeded failure whose outcome is unknown for a write.</returns>
    private static CoordinationException TooLarge(bool write, int limit)
    {
        var allowed = limit.ToString(CultureInfo.InvariantCulture);
        return new CoordinationException(
            CoordinationErrorCodes.LimitExceeded,
            write,
            EtcdFailures.FailedPrefix
                + "the answer is longer than the "
                + allowed
                + " bytes that MaxResponseBytes allows."
        );
    }

    /// <summary>
    /// Creates the failure of an answer to an authentication longer than the seam reads.
    /// </summary>
    /// <param name="limit">The most bytes that the seam reads of the answer.</param>
    /// <returns>A limit-exceeded failure whose outcome is known, since an authentication writes nothing.</returns>
    private static CoordinationException AuthenticationTooLarge(int limit)
    {
        var allowed = limit.ToString(CultureInfo.InvariantCulture);
        return new CoordinationException(
            CoordinationErrorCodes.LimitExceeded,
            false,
            EtcdFailures.FailedPrefix
                + "the answer to the authentication is longer than the "
                + allowed
                + " bytes that the seam reads of it."
        );
    }

    /// <summary>
    /// Tells whether an answer leaves the next request on the same endpoint: an answer that etcd itself gave.
    /// </summary>
    /// <param name="status">The status of the answer.</param>
    /// <param name="namesLease">True when the request names a lease, so that a 404 means the lease is gone.</param>
    /// <returns>True for 200, 400, 401 and 403, and for 404 to a request that names a lease.</returns>
    private static bool KeepsEndpoint(HttpStatusCode status, bool namesLease) =>
        status
            is HttpStatusCode.OK
                or HttpStatusCode.BadRequest
                or HttpStatusCode.Unauthorized
                or HttpStatusCode.Forbidden
        || (status == HttpStatusCode.NotFound && namesLease);

    /// <summary>
    /// Moves the next request to the next endpoint, unless another request already moved it.
    /// </summary>
    /// <param name="index">The index of the endpoint the failed request or watch went to.</param>
    public void MoveToNextEndpoint(int index)
    {
        Interlocked.CompareExchange(
            ref endpointIndex,
            (index + 1) % Settings.Endpoints.Length,
            index
        );
    }

    /// <summary>
    /// Refuses to send anything when an endpoint is plain http to a remote host and the host did not allow it.
    /// </summary>
    /// <exception cref="CoordinationException">The endpoints break the TLS rule.</exception>
    private void EnsureAllowed()
    {
        if (!IsAllowed)
        {
            throw new CoordinationException(
                CoordinationErrorCodes.Unsupported,
                false,
                EtcdEndpoints.UnencryptedMessage
            );
        }
    }

    /// <summary>
    /// Authenticates the user, unless another request already replaced the token that failed.
    /// </summary>
    /// <param name="stale">The token that was sent, or null when none was.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>
    /// The kept token, which is a new one unless another request already replaced <paramref name="stale"/>.
    /// </returns>
    private async ValueTask<string> RenewTokenAsync(
        string? stale,
        CancellationToken cancellationToken
    )
    {
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var current = Volatile.Read(ref token);
            if (current is not null && !string.Equals(current, stale, StringComparison.Ordinal))
            {
                return current;
            }

            var renewed = await RequestTokenAsync(cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref token, renewed);
            return renewed;
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>
    /// Asks etcd for a token for the user.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The token.</returns>
    private async ValueTask<string> RequestTokenAsync(CancellationToken cancellationToken)
    {
        EnsureAllowed();

        var credentials = Credentials
            ?? throw new InvalidOperationException(
                "The provider has no etcd user to authenticate."
            );

        var operation = EtcdOperations.Authenticate;
        var authenticate = new EtcdAuthenticateRequest
        {
            Name = credentials.UserName,
            Password = credentials.Password,
        };
        // The body holds the password, so it lives in a pinned buffer that is zeroed once the request is sent.
        var characters = credentials.UserName.Length + credentials.Password.Length;
        using var body = EtcdSecretBuffer.ForJson(characters);
        // The block ends before the body is read, since disposing the writer flushes what it holds into the body.
        using (var writer = new Utf8JsonWriter(body))
        {
            JsonSerializer.Serialize(writer, authenticate, operation.RequestInfo);
        }

        // The answer holds the token, so it is read into a pinned buffer that is zeroed once the token is read.
        var answerLimit = Math.Min(Settings.MaxResponseBytes, AuthenticationAnswerBytes);
        using var answer = new EtcdSecretBuffer(answerLimit + 1);
        var post = new EtcdPost(operation.Path, body.WrittenMemory, operation.Write);
        var status = await PostForSecretAsync(post, answer, cancellationToken)
            .ConfigureAwait(false);

        if (
            status
            is HttpStatusCode.BadRequest
                or HttpStatusCode.Unauthorized
                or HttpStatusCode.Forbidden
        )
        {
            var refusal = ReadError(answer.WrittenMemory.Span);
            var description = EtcdFailures.Describe(status, refusal);
            throw new CoordinationException(
                CoordinationErrorCodes.AccessDenied,
                false,
                AuthenticationRefusedPrefix + description
            );
        }

        if (status != HttpStatusCode.OK)
        {
            var error = ReadError(answer.WrittenMemory.Span);
            throw EtcdFailures.FromStatus(status, error, false);
        }

        var response = Deserialize(
            answer.WrittenMemory.Span,
            operation.ResponseInfo,
            operation.Write
        );
        if (string.IsNullOrEmpty(response.Token))
        {
            var noToken = new JsonException(
                "The etcd server answered the authentication with no token."
            );
            throw EtcdFailures.Lost(noToken, false);
        }

        return response.Token;
    }

    /// <summary>
    /// Reads the body of an answer with the status 200.
    /// </summary>
    /// <typeparam name="TResponse">The type of the answer.</typeparam>
    /// <param name="answer">The body.</param>
    /// <param name="responseInfo">The serialization metadata of the answer.</param>
    /// <param name="write">True when the request writes, so it may have taken effect.</param>
    /// <returns>The answer.</returns>
    private static TResponse Deserialize<TResponse>(
        ReadOnlySpan<byte> answer,
        JsonTypeInfo<TResponse> responseInfo,
        bool write
    )
        where TResponse : class
    {
        TResponse? response;
        try
        {
            response = JsonSerializer.Deserialize(answer, responseInfo);
        }
        catch (JsonException exception)
        {
            throw EtcdFailures.Lost(exception, write);
        }

        if (response is not null)
        {
            return response;
        }

        var noMessage = new JsonException("The etcd server answered 200 with no message.");
        throw EtcdFailures.Lost(noMessage, write);
    }

    /// <summary>
    /// Creates the exception for an answer whose status is not 200.
    /// </summary>
    /// <param name="status">The status of the answer.</param>
    /// <param name="answer">The body of the answer.</param>
    /// <param name="write">True when the request writes, so it may have taken effect.</param>
    /// <param name="namesLease">True when the request names a lease, so that a 404 means the lease is gone.</param>
    /// <returns>
    /// An <see cref="EtcdLeaseNotFoundException"/> for 404 to a request that names a lease, else a failure by status.
    /// </returns>
    private static Exception Fail(
        HttpStatusCode status,
        ReadOnlySpan<byte> answer,
        bool write,
        bool namesLease
    )
    {
        var error = ReadError(answer);

        if (status == HttpStatusCode.NotFound && namesLease)
        {
            var description = EtcdFailures.Describe(status, error);
            return new EtcdLeaseNotFoundException(description);
        }

        return EtcdFailures.FromStatus(status, error, write);
    }

    /// <summary>
    /// Reads the body of a failed answer.
    /// </summary>
    /// <param name="answer">The body of the answer.</param>
    /// <returns>The error, or null when the body is not one.</returns>
    private static EtcdErrorResponse? ReadError(ReadOnlySpan<byte> answer)
    {
        try
        {
            return JsonSerializer.Deserialize(answer, EtcdJsonContext.Default.EtcdErrorResponse);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
