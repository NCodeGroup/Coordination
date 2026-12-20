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
    /// Gets the endpoint that the next request goes to.
    /// </summary>
    public Uri CurrentEndpoint => Settings.Endpoints[Volatile.Read(ref endpointIndex)];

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
    /// Sets the token that requests send, for a test.
    /// </summary>
    /// <param name="value">The token.</param>
    internal void UseToken(string value)
    {
        Volatile.Write(ref token, value);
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

        var requestBytes = EtcdRequestSize.Of(request);
        return SendAsync(
            "v3/kv/range",
            request,
            EtcdJsonContext.Default.EtcdRangeRequest,
            EtcdJsonContext.Default.EtcdRangeResponse,
            requestBytes,
            write: false,
            namesLease: false,
            cancellationToken
        );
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

        var requestBytes = EtcdRequestSize.Of(request);
        var namesLease = EtcdLeaseUse.Names(request);
        return SendAsync(
            "v3/kv/put",
            request,
            EtcdJsonContext.Default.EtcdPutRequest,
            EtcdJsonContext.Default.EtcdPutResponse,
            requestBytes,
            write: true,
            namesLease,
            cancellationToken
        );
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

        var requestBytes = EtcdRequestSize.Of(request);
        return SendAsync(
            "v3/kv/deleterange",
            request,
            EtcdJsonContext.Default.EtcdDeleteRangeRequest,
            EtcdJsonContext.Default.EtcdDeleteRangeResponse,
            requestBytes,
            write: true,
            namesLease: false,
            cancellationToken
        );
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

        var requestBytes = EtcdRequestSize.Of(request);
        var namesLease = EtcdLeaseUse.Names(request);
        return SendAsync(
            "v3/kv/txn",
            request,
            EtcdJsonContext.Default.EtcdTxnRequest,
            EtcdJsonContext.Default.EtcdTxnResponse,
            requestBytes,
            write: true,
            namesLease,
            cancellationToken
        );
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
        return SendAsync(
            "v3/lease/grant",
            lease,
            EtcdJsonContext.Default.EtcdLeaseRequest,
            EtcdJsonContext.Default.EtcdLeaseResponse,
            0,
            write: true,
            namesLease: false,
            cancellationToken
        );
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
        return SendAsync(
            "v3/lease/revoke",
            lease,
            EtcdJsonContext.Default.EtcdLeaseRequest,
            EtcdJsonContext.Default.EtcdLeaseResponse,
            0,
            write: true,
            namesLease: true,
            cancellationToken
        );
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
        var response = await SendAsync(
                "v3/lease/keepalive",
                lease,
                EtcdJsonContext.Default.EtcdLeaseRequest,
                EtcdJsonContext.Default.EtcdLeaseKeepAliveResponse,
                0,
                write: true,
                namesLease: true,
                cancellationToken
            )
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
        return SendAsync(
            "v3/lease/timetolive",
            lease,
            EtcdJsonContext.Default.EtcdLeaseRequest,
            EtcdJsonContext.Default.EtcdLeaseResponse,
            0,
            write: false,
            namesLease: true,
            cancellationToken
        );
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
        return SendAsync(
            "v3/maintenance/status",
            status,
            EtcdJsonContext.Default.EtcdStatusRequest,
            EtcdJsonContext.Default.EtcdStatusResponse,
            0,
            write: false,
            namesLease: false,
            cancellationToken
        );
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
        return SendAsync(
            "v3/cluster/member/list",
            members,
            EtcdJsonContext.Default.EtcdMemberListRequest,
            EtcdJsonContext.Default.EtcdMemberListResponse,
            0,
            write: false,
            namesLease: false,
            cancellationToken
        );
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
    /// <param name="path">The path of the request, relative to the endpoint.</param>
    /// <param name="request">The request.</param>
    /// <param name="requestInfo">The serialization metadata of the request.</param>
    /// <param name="responseInfo">The serialization metadata of the answer.</param>
    /// <param name="requestBytes">The bytes of keys and values the request carries.</param>
    /// <param name="write">True when the request writes, so it may have taken effect when it fails.</param>
    /// <param name="namesLease">True when the request names a lease, so that a 404 means the lease is gone.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The answer of etcd.</returns>
    private async ValueTask<TResponse> SendAsync<TRequest, TResponse>(
        string path,
        TRequest request,
        JsonTypeInfo<TRequest> requestInfo,
        JsonTypeInfo<TResponse> responseInfo,
        long requestBytes,
        bool write,
        bool namesLease,
        CancellationToken cancellationToken
    )
        where TResponse : class
    {
        EnsureAllowed();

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

        var body = JsonSerializer.SerializeToUtf8Bytes(request, requestInfo);

        string? sent = null;
        if (Credentials is not null)
        {
            sent = Volatile.Read(ref token)
                ?? await RenewTokenAsync(null, cancellationToken).ConfigureAwait(false);
        }

        var (status, answer) = await PostAsync(
                path,
                body,
                sent,
                write,
                namesLease,
                cancellationToken
            )
            .ConfigureAwait(false);

        if (status == HttpStatusCode.Unauthorized && Credentials is not null)
        {
            var renewed = await RenewTokenAsync(sent, cancellationToken).ConfigureAwait(false);
            (status, answer) = await PostAsync(
                    path,
                    body,
                    renewed,
                    write,
                    namesLease,
                    cancellationToken
                )
                .ConfigureAwait(false);
        }

        if (status == HttpStatusCode.OK)
        {
            return Deserialize(answer.Span, responseInfo, write);
        }

        throw Fail(status, answer.Span, write, namesLease);
    }

    /// <summary>
    /// Posts a request to the current endpoint and reads the whole answer.
    /// </summary>
    /// <param name="path">The path of the request, relative to the endpoint.</param>
    /// <param name="body">The JSON body of the request.</param>
    /// <param name="authorization">The token to send, or null to send none.</param>
    /// <param name="write">True when the request writes, so it may have taken effect when it fails.</param>
    /// <param name="namesLease">True when the request names a lease, so that a 404 means the lease is gone.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The status and the body of the answer.</returns>
    private async ValueTask<(HttpStatusCode Status, ReadOnlyMemory<byte> Body)> PostAsync(
        string path,
        ReadOnlyMemory<byte> body,
        string? authorization,
        bool write,
        bool namesLease,
        CancellationToken cancellationToken
    )
    {
        var index = Volatile.Read(ref endpointIndex);

        using var content = new ReadOnlyMemoryContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        var uri = new Uri(Settings.Endpoints[index], path);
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
            answer = await ReadBodyAsync(response.Content, write, timeout.Token)
                .ConfigureAwait(false);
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
    /// The body declares or holds more bytes than <see cref="EtcdSettings.MaxResponseBytes"/>.
    /// </exception>
    private async ValueTask<ReadOnlyMemory<byte>> ReadBodyAsync(
        HttpContent content,
        bool write,
        CancellationToken cancellationToken
    )
    {
        var limit = Settings.MaxResponseBytes;
        var declared = content.Headers.ContentLength;
        if (declared > limit)
        {
            throw TooLarge(write);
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
                throw TooLarge(write);
            }
        }
    }

    /// <summary>
    /// Creates the failure of an answer longer than the settings allow.
    /// </summary>
    /// <param name="write">True when the request writes, so it may have taken effect.</param>
    /// <returns>A limit-exceeded failure whose outcome is unknown for a write.</returns>
    private CoordinationException TooLarge(bool write)
    {
        var allowed = Settings.MaxResponseBytes.ToString(CultureInfo.InvariantCulture);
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
            JsonSerializer.Serialize(
                writer,
                authenticate,
                EtcdJsonContext.Default.EtcdAuthenticateRequest
            );
        }

        var (status, answer) = await PostAsync(
                "v3/auth/authenticate",
                body.WrittenMemory,
                null,
                false,
                false,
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

        var response = Deserialize(
            answer.Span,
            EtcdJsonContext.Default.EtcdAuthenticateResponse,
            write: false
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
