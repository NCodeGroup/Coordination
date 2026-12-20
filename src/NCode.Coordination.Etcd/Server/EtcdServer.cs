// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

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
    /// The bytes the seam reads an answer into first, when the answer declares no length.
    /// </summary>
    private const int FirstReadBytes = 4_096;

    /// <summary>
    /// The most bytes that the seam reads of the answer to an authentication, which holds the token.
    /// </summary>
    public const int AuthenticationAnswerBytes = 16_384;

    /// <summary>
    /// The token that the requests send, or null before the first authentication.
    /// </summary>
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
    /// Gets a value that says whether the seam authenticates a user.
    /// </summary>
    public bool HasUser => Credentials is not null;

    /// <summary>
    /// Gets a value that says whether the client that sends the requests has a timeout, which ends a watch stream.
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
    /// Gets a value that says whether the endpoints keep the TLS rule, so that requests may go out.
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
        await RenewTokenAsync(staleToken, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends a request and reads its answer.
    /// </summary>
    /// <typeparam name="TRequest">The type of the request.</typeparam>
    /// <typeparam name="TResponse">The type of the answer.</typeparam>
    /// <param name="operation">The description of the request.</param>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The answer of etcd.</returns>
    private async ValueTask<TResponse> SendAsync<TRequest, TResponse>(
        EtcdOperation<TRequest, TResponse> operation,
        TRequest request,
        CancellationToken cancellationToken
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
        using (var writer = new Utf8JsonWriter(body))
        {
            JsonSerializer.Serialize(writer, request, operation.RequestInfo);
        }

        var namesLease = operation.NamesLease(request);

        string? sent = null;
        if (Credentials is not null)
        {
            sent = Volatile.Read(ref token)
                ?? await RenewTokenAsync(null, cancellationToken).ConfigureAwait(false);
        }

        var (status, answer) = await PostAsync(
                operation,
                body.WrittenMemory,
                sent,
                namesLease,
                null,
                cancellationToken
            )
            .ConfigureAwait(false);

        if (status == HttpStatusCode.Unauthorized && Credentials is not null)
        {
            var renewed = await RenewTokenAsync(sent, cancellationToken).ConfigureAwait(false);
            (status, answer) = await PostAsync(
                    operation,
                    body.WrittenMemory,
                    renewed,
                    namesLease,
                    null,
                    cancellationToken
                )
                .ConfigureAwait(false);
        }

        if (status == HttpStatusCode.OK)
        {
            return Deserialize(answer.Span, operation.ResponseInfo, operation.Write);
        }

        throw Fail(status, answer.Span, operation.Write, namesLease);
    }

    /// <summary>
    /// Posts a request to the current endpoint and reads the whole answer.
    /// </summary>
    /// <typeparam name="TRequest">The type of the request.</typeparam>
    /// <typeparam name="TResponse">The type of the answer.</typeparam>
    /// <param name="operation">The description of the request, whose path and kind the post uses.</param>
    /// <param name="body">The JSON body of the request.</param>
    /// <param name="authorization">The token to send, or null to send none.</param>
    /// <param name="namesLease">True when the request names a lease, so that a 404 means the lease is gone.</param>
    /// <param name="secretAnswer">The pinned buffer that the answer is read into when it holds a secret, or null.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The status and the body of the answer.</returns>
    private async ValueTask<(HttpStatusCode Status, ReadOnlyMemory<byte> Body)> PostAsync<
        TRequest,
        TResponse
    >(
        EtcdOperation<TRequest, TResponse> operation,
        ReadOnlyMemory<byte> body,
        string? authorization,
        bool namesLease,
        EtcdSecretBuffer? secretAnswer,
        CancellationToken cancellationToken
    )
        where TResponse : class
    {
        var write = operation.Write;
        var index = Volatile.Read(ref endpointIndex);

        using var content = new ReadOnlyMemoryContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        var uri = new Uri(Settings.Endpoints[index], operation.Path);
        using var message = new HttpRequestMessage(HttpMethod.Post, uri) { Content = content };
        if (authorization is not null)
        {
            message.Headers.TryAddWithoutValidation("Authorization", authorization);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Settings.RequestTimeout);

        HttpStatusCode status;
        ReadOnlyMemory<byte> answer;
        try
        {
            using var response = await Transport
                .Client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            status = response.StatusCode;
            if (secretAnswer is null)
            {
                answer = await ReadBodyAsync(response.Content, write, timeout.Token)
                    .ConfigureAwait(false);
            }
            else
            {
                answer = await ReadSecretBodyAsync(response.Content, secretAnswer, timeout.Token)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException exception)
            when (!cancellationToken.IsCancellationRequested)
        {
            MoveToNextEndpoint(index);
            throw EtcdFailures.Lost(exception, write);
        }
        catch (IOException exception)
        {
            MoveToNextEndpoint(index);
            throw EtcdFailures.Lost(exception, write);
        }
        catch (HttpRequestException exception)
        {
            MoveToNextEndpoint(index);
            throw EtcdFailures.IsNotSent(exception)
                ? EtcdFailures.NotSent(exception)
                : EtcdFailures.Lost(exception, write);
        }

        if (!KeepsEndpoint(status, namesLease))
        {
            MoveToNextEndpoint(index);
        }

        return (status, answer);
    }

    /// <summary>
    /// Reads the body of an answer as its bytes arrive, and refuses one longer than the settings allow.
    /// </summary>
    /// <param name="content">The body of the answer.</param>
    /// <param name="write">True when the request writes, so it may have taken effect.</param>
    /// <param name="cancellationToken">The token that cancels the read.</param>
    /// <returns>The bytes of the body.</returns>
    /// <exception cref="CoordinationException">
    /// The body declares or holds more bytes than <see cref="EtcdSettings.MaxResponseBytes"/>, or than the longest
    /// array holds.
    /// </exception>
    private async ValueTask<ReadOnlyMemory<byte>> ReadBodyAsync(
        HttpContent content,
        bool write,
        CancellationToken cancellationToken
    )
    {
        var limit = Math.Min(Settings.MaxResponseBytes, Array.MaxLength - 1);
        var declared = content.Headers.ContentLength;
        if (declared > limit)
        {
            throw TooLarge(write, limit);
        }

        var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var size = (int)Math.Min(declared ?? FirstReadBytes, limit) + 1;
        var buffer = new byte[size];
        var length = 0;
        while (true)
        {
            if (length == buffer.Length)
            {
                var grown = (int)Math.Min(2L * buffer.Length, limit + 1L);
                Array.Resize(ref buffer, grown);
            }

            var free = buffer.AsMemory(length);
            var read = await stream.ReadAsync(free, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return buffer.AsMemory(0, length);
            }

            length += read;
            if (length > limit)
            {
                throw TooLarge(write, limit);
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
    /// Reads the body of an answer that holds a secret into a pinned buffer, and refuses one longer than the buffer
    /// holds with a byte to spare.
    /// </summary>
    /// <param name="content">The body of the answer.</param>
    /// <param name="destination">The pinned buffer, which its owner zeroes.</param>
    /// <param name="cancellationToken">The token that cancels the read.</param>
    /// <returns>The bytes of the body, in the buffer.</returns>
    /// <exception cref="CoordinationException">The body declares or holds more bytes than the buffer reads.</exception>
    private static async ValueTask<ReadOnlyMemory<byte>> ReadSecretBodyAsync(
        HttpContent content,
        EtcdSecretBuffer destination,
        CancellationToken cancellationToken
    )
    {
        var limit = destination.Capacity - 1;
        if (content.Headers.ContentLength > limit)
        {
            throw AuthenticationTooLarge(limit);
        }

        var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        while (true)
        {
            var free = destination.GetMemory();
            var read = await stream.ReadAsync(free, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return destination.WrittenMemory;
            }

            destination.Advance(read);
            if (destination.WrittenCount > limit)
            {
                throw AuthenticationTooLarge(limit);
            }
        }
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
    /// <param name="index">The index of the endpoint the failed request went to.</param>
    private void MoveToNextEndpoint(int index)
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
        using (var writer = new Utf8JsonWriter(body))
        {
            JsonSerializer.Serialize(writer, authenticate, operation.RequestInfo);
        }

        // The answer holds the token, so it is read into a pinned buffer that is zeroed once the token is read.
        var answerLimit = Math.Min(Settings.MaxResponseBytes, AuthenticationAnswerBytes);
        using var answerBuffer = new EtcdSecretBuffer(answerLimit + 1);
        var (status, answer) = await PostAsync(
                operation,
                body.WrittenMemory,
                null,
                false,
                answerBuffer,
                cancellationToken
            )
            .ConfigureAwait(false);

        if (
            status
            is HttpStatusCode.BadRequest
                or HttpStatusCode.Unauthorized
                or HttpStatusCode.Forbidden
        )
        {
            var refusal = ReadError(answer.Span);
            var description = EtcdFailures.Describe(status, refusal);
            throw new CoordinationException(
                CoordinationErrorCodes.AccessDenied,
                false,
                AuthenticationRefusedPrefix + description
            );
        }

        if (status != HttpStatusCode.OK)
        {
            var error = ReadError(answer.Span);
            throw EtcdFailures.FromStatus(status, error, false);
        }

        var response = Deserialize(answer.Span, operation.ResponseInfo, operation.Write);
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
