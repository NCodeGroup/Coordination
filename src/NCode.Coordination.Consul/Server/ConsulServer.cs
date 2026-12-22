// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Buffers;
using System.Collections.Immutable;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Text.Unicode;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Server;

/// <summary>
/// The seam between the provider and Consul's HTTP API: builds every request, sends it with the token and the
/// datacenter, and classifies every failure.
/// </summary>
/// <param name="transport">The transport whose client sends the requests, which this class never disposes.</param>
/// <param name="settings">The settings, whose address, token, timeouts and size limit every request uses.</param>
// ADR-1039 rules 3 to 6.
internal sealed class ConsulServer(ConsulTransport transport, ConsulSettings settings)
{
    /// <summary>
    /// The header that carries the ACL token.
    /// </summary>
    public const string TokenHeader = "X-Consul-Token";

    /// <summary>
    /// The header in which Consul reports the index of an answer.
    /// </summary>
    public const string IndexHeader = "X-Consul-Index";

    /// <summary>
    /// The most bytes of body that the seam sends in one request: Consul's limit for a transaction.
    /// </summary>
    public const int MaxBodyBytes = 524_288;

    /// <summary>
    /// The most characters of a failed answer's text that the seam keeps in a failure's message.
    /// </summary>
    public const int MaxErrorTextLength = 256;

    /// <summary>
    /// The most operations that the seam sends in one transaction: Consul's limit.
    /// </summary>
    public const int MaxOperations = 64;

    /// <summary>
    /// The most bytes that the first read of an answer asks room for, before any byte of the answer arrives.
    /// </summary>
    public const int FirstReadBytes = 16_384;

    /// <summary>
    /// The path of the key-value store, which a key's path follows.
    /// </summary>
    private const string KvPath = "v1/kv/";

    /// <summary>
    /// The media type of a body of JSON.
    /// </summary>
    private const string JsonMediaType = "application/json";

    /// <summary>
    /// The query part that makes a read consistent.
    /// </summary>
    private const string ConsistentPart = "consistent";

    /// <summary>
    /// Gets the settings.
    /// </summary>
    public ConsulSettings Settings { get; } = settings;

    /// <summary>
    /// Gets a value indicating whether the client that sends the requests has a timeout that would end a blocking
    /// query before it answers.
    /// </summary>
    public bool ClientTimeoutTooShort
    {
        get
        {
            var timeout = Transport.Client.Timeout;
            return timeout != Timeout.InfiniteTimeSpan && timeout <= Settings.BlockingTimeout;
        }
    }

    /// <summary>
    /// Gets the transport whose client sends the requests.
    /// </summary>
    private ConsulTransport Transport { get; } = transport;

    /// <summary>
    /// Gets a value indicating whether the address keeps the TLS rule, so that requests may go out.
    /// </summary>
    private bool IsAllowed { get; } =
        ConsulAddress.IsAllowed(settings.Address, settings.AllowUnencryptedConnections);

    /// <summary>
    /// Reads a key, or the keys under a prefix.
    /// </summary>
    /// <param name="path">The path of the key or of the prefix.</param>
    /// <param name="read">How the read asks Consul to answer.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The entries found, none when the path does not exist, and the index of the answer.</returns>
    /// <exception cref="ArgumentNullException">The path is null.</exception>
    /// <exception cref="ArgumentException">The read is both consistent and blocking.</exception>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public async ValueTask<ConsulKvRead> ReadAsync(
        string path,
        ConsulRead read,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(path);

        if (read.Consistent && read.WaitIndex is not null)
        {
            throw new ArgumentException(
                "A read is consistent or blocking, not both: Consul refuses the two together.",
                nameof(read)
            );
        }

        var recurse = read.Recurse ? "recurse" : null;
        var consistent = read.Consistent ? ConsistentPart : null;
        var (index, wait) = WaitParts(read.WaitIndex);
        var requestPath = BuildPath(KvPath, path, recurse, consistent, index, wait);
        var request = new ConsulRequest(HttpMethod.Get, requestPath, write: false)
        {
            Blocking = read.WaitIndex is not null,
        };
        var info = ConsulJsonContext.Default.ConsulKvEntryArray;
        var (status, entries, answerIndex) = await SendAsync(
                request,
                info,
                takesNotFound: true,
                takesConflict: false,
                cancellationToken
            )
            .ConfigureAwait(false);

        if (status == HttpStatusCode.NotFound || entries is null)
        {
            return new ConsulKvRead([], answerIndex);
        }

        var found = ImmutableCollectionsMarshal.AsImmutableArray(entries);
        return new ConsulKvRead(found, answerIndex);
    }

    /// <summary>
    /// Lists the keys directly under a prefix, as Consul lists them: a key with a "/" after the prefix is cut at it.
    /// </summary>
    /// <param name="prefix">The prefix.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The keys, none when the prefix does not exist.</returns>
    /// <exception cref="ArgumentNullException">The prefix is null.</exception>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public async ValueTask<ImmutableArray<string>> KeysAsync(
        string prefix,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(prefix);

        var requestPath = BuildPath(KvPath, prefix, "keys", "separator=/");
        var request = new ConsulRequest(HttpMethod.Get, requestPath, write: false);
        var info = ConsulJsonContext.Default.StringArray;
        var (status, keys, _) = await SendAsync(
                request,
                info,
                takesNotFound: true,
                takesConflict: false,
                cancellationToken
            )
            .ConfigureAwait(false);

        if (status == HttpStatusCode.NotFound || keys is null)
        {
            return [];
        }

        return ImmutableCollectionsMarshal.AsImmutableArray(keys);
    }

    /// <summary>
    /// Writes a key's value, as the raw bytes of the request's body.
    /// </summary>
    /// <remarks>
    /// The call reads <paramref name="value"/> until its task completes and keeps no reference to it after, so the
    /// caller leaves the bytes unchanged until then and may reuse them once it completes.
    /// </remarks>
    /// <param name="path">The path of the key.</param>
    /// <param name="value">The value.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>True when Consul wrote the key.</returns>
    /// <exception cref="ArgumentNullException">The path is null.</exception>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public async ValueTask<bool> PutAsync(
        string path,
        ReadOnlyMemory<byte> value,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(path);

        var requestPath = BuildPath(KvPath, path);
        var request = new ConsulRequest(HttpMethod.Put, requestPath, write: true)
        {
            Body = value,
            ContentType = "application/octet-stream",
        };
        var info = ConsulJsonContext.Default.Boolean;
        var (_, written, _) = await SendAsync(
                request,
                info,
                takesNotFound: false,
                takesConflict: false,
                cancellationToken
            )
            .ConfigureAwait(false);

        return written;
    }

    /// <summary>
    /// Deletes a key.
    /// </summary>
    /// <param name="path">The path of the key.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>True when Consul deleted the key.</returns>
    /// <exception cref="ArgumentNullException">The path is null.</exception>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public async ValueTask<bool> DeleteAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);

        var requestPath = BuildPath(KvPath, path);
        var request = new ConsulRequest(HttpMethod.Delete, requestPath, write: true);
        var info = ConsulJsonContext.Default.Boolean;
        var (_, deleted, _) = await SendAsync(
                request,
                info,
                takesNotFound: false,
                takesConflict: false,
                cancellationToken
            )
            .ConfigureAwait(false);

        return deleted;
    }

    /// <summary>
    /// Asks which server leads the cluster.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The address of the leader, or an empty string when the cluster has none.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public async ValueTask<string> LeaderAsync(CancellationToken cancellationToken)
    {
        var requestPath = BuildPath("v1/status/leader", null);
        var request = new ConsulRequest(HttpMethod.Get, requestPath, write: false);
        var info = ConsulJsonContext.Default.String;
        var (_, leader, _) = await SendAsync(
                request,
                info,
                takesNotFound: false,
                takesConflict: false,
                cancellationToken
            )
            .ConfigureAwait(false);

        return leader ?? string.Empty;
    }

    /// <summary>
    /// Lists the servers of the cluster.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The addresses of the servers.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public async ValueTask<ImmutableArray<string>> PeersAsync(CancellationToken cancellationToken)
    {
        var requestPath = BuildPath("v1/status/peers", null);
        var request = new ConsulRequest(HttpMethod.Get, requestPath, write: false);
        var info = ConsulJsonContext.Default.StringArray;
        var (_, peers, _) = await SendAsync(
                request,
                info,
                takesNotFound: false,
                takesConflict: false,
                cancellationToken
            )
            .ConfigureAwait(false);

        if (peers is null)
        {
            return [];
        }

        return ImmutableCollectionsMarshal.AsImmutableArray(peers);
    }

    /// <summary>
    /// Asks the agent for its version, which names no datacenter.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The version.</returns>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public async ValueTask<ConsulVersion> VersionAsync(CancellationToken cancellationToken)
    {
        var request = new ConsulRequest(HttpMethod.Get, "v1/agent/version", write: false);
        var info = ConsulJsonContext.Default.ConsulVersion;
        var (_, version, _) = await SendAsync(
                request,
                info,
                takesNotFound: false,
                takesConflict: false,
                cancellationToken
            )
            .ConfigureAwait(false);

        return version ?? new ConsulVersion();
    }

    /// <summary>
    /// Makes the operations of a transaction on the key-value store, all or none.
    /// </summary>
    /// <param name="operations">The operations, in the order Consul makes them.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>
    /// Whether Consul committed the transaction, with the entries of the operations when it did, and the failures of
    /// the operations when it rolled the transaction back.
    /// </returns>
    /// <exception cref="ArgumentNullException">The operations are null.</exception>
    /// <exception cref="ArgumentException">The transaction holds no operation.</exception>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public async ValueTask<ConsulTxnOutcome> TransactAsync(
        IReadOnlyList<ConsulTxnKv> operations,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(operations);

        if (operations.Count == 0)
        {
            throw new ArgumentException(
                "A transaction holds at least one operation.",
                nameof(operations)
            );
        }

        if (operations.Count > MaxOperations)
        {
            throw TooManyOperations(operations.Count);
        }

        var wire = new ConsulTxnOperation[operations.Count];
        var readOnly = true;
        var position = 0;
        foreach (var operation in operations)
        {
            wire[position] = new ConsulTxnOperation { Kv = operation };
            position++;

            if (!IsReadOnly(operation.Verb))
            {
                readOnly = false;
            }
        }

        var consistent = readOnly ? ConsistentPart : null;
        var write = !readOnly;
        // The body holds no secret, as an answer doesn't, so it is written into an array from the shared pool, which
        // stays rented until the request is sent.
        using var body = new ConsulPooledBuffer();
        WriteJson(body, wire, ConsulJsonContext.Default.ConsulTxnOperationArray);
        var requestPath = BuildPath("v1/txn", null, consistent);
        var request = new ConsulRequest(HttpMethod.Put, requestPath, write)
        {
            Body = body.WrittenMemory,
            ContentType = JsonMediaType,
        };
        var info = ConsulJsonContext.Default.ConsulTxnResponse;
        var (status, answer, _) = await SendAsync(
                request,
                info,
                takesNotFound: false,
                takesConflict: true,
                cancellationToken
            )
            .ConfigureAwait(false);
        var response = answer ?? new ConsulTxnResponse();

        if (status == HttpStatusCode.Conflict)
        {
            if (response.Errors.Length == 0)
            {
                var noErrors = new JsonException(
                    "The Consul server rolled the transaction back and named no failure."
                );
                throw ConsulFailures.Lost(noErrors, write);
            }

            var errors = ImmutableCollectionsMarshal.AsImmutableArray(response.Errors);
            return new ConsulTxnOutcome(false, [], errors);
        }

        var results = ImmutableArray.CreateBuilder<ConsulKvEntry>(response.Results.Length);
        foreach (var result in response.Results)
        {
            if (result.Kv is { } entry)
            {
                results.Add(entry);
            }
        }

        var committed = results.ToImmutable();
        return new ConsulTxnOutcome(true, committed, []);
    }

    /// <summary>
    /// Creates a session.
    /// </summary>
    /// <param name="create">The session to create.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The ID of the session created.</returns>
    /// <exception cref="ArgumentNullException">The session to create is null.</exception>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public async ValueTask<string> CreateSessionAsync(
        ConsulSessionCreateRequest create,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(create);

        using var body = new ConsulPooledBuffer();
        WriteJson(body, create, ConsulJsonContext.Default.ConsulSessionCreateRequest);
        var requestPath = BuildPath("v1/session/create", null);
        var request = new ConsulRequest(HttpMethod.Put, requestPath, write: true)
        {
            Body = body.WrittenMemory,
            ContentType = JsonMediaType,
        };
        var info = ConsulJsonContext.Default.ConsulSessionCreateResponse;
        var (_, response, _) = await SendAsync(
                request,
                info,
                takesNotFound: false,
                takesConflict: false,
                cancellationToken
            )
            .ConfigureAwait(false);

        if (string.IsNullOrEmpty(response?.Id))
        {
            var noId = new JsonException("The Consul server created a session and named no ID.");
            throw ConsulFailures.Lost(noId, write: true);
        }

        return response.Id;
    }

    /// <summary>
    /// Renews a session, which restarts its time to live. The provider renews no session yet: the primitives that keep
    /// a session renew it once they are built.
    /// </summary>
    /// <param name="id">The ID of the session.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The session, or null when it does not exist.</returns>
    /// <exception cref="ArgumentNullException">The ID is null.</exception>
    /// <exception cref="ArgumentException">The ID is not a GUID.</exception>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public async ValueTask<ConsulSession?> RenewSessionAsync(
        string id,
        CancellationToken cancellationToken
    )
    {
        EnsureSessionId(id);

        var requestPath = BuildPath("v1/session/renew/", id);
        var request = new ConsulRequest(HttpMethod.Put, requestPath, write: true);
        var info = ConsulJsonContext.Default.ConsulSessionArray;
        var (status, sessions, _) = await SendAsync(
                request,
                info,
                takesNotFound: true,
                takesConflict: false,
                cancellationToken
            )
            .ConfigureAwait(false);

        if (status == HttpStatusCode.NotFound || sessions is null || sessions.Length == 0)
        {
            return null;
        }

        return sessions[0];
    }

    /// <summary>
    /// Destroys a session.
    /// </summary>
    /// <param name="id">The ID of the session.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>True when Consul destroyed the session.</returns>
    /// <exception cref="ArgumentNullException">The ID is null.</exception>
    /// <exception cref="ArgumentException">The ID is not a GUID.</exception>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public async ValueTask<bool> DestroySessionAsync(string id, CancellationToken cancellationToken)
    {
        EnsureSessionId(id);

        var requestPath = BuildPath("v1/session/destroy/", id);
        var request = new ConsulRequest(HttpMethod.Put, requestPath, write: true);
        var info = ConsulJsonContext.Default.Boolean;
        var (_, destroyed, _) = await SendAsync(
                request,
                info,
                takesNotFound: false,
                takesConflict: false,
                cancellationToken
            )
            .ConfigureAwait(false);

        return destroyed;
    }

    /// <summary>
    /// Reads a session, and waits for a change of it when the read blocks. The provider reads no session yet: the
    /// primitives that keep a session read it once they are built.
    /// </summary>
    /// <param name="id">The ID of the session.</param>
    /// <param name="waitIndex">The index after which Consul answers, or null for a read that does not block.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The session, which is null when it does not exist, and the index of the answer.</returns>
    /// <exception cref="ArgumentNullException">The ID is null.</exception>
    /// <exception cref="ArgumentException">The ID is not a GUID.</exception>
    /// <exception cref="CoordinationException">The request failed.</exception>
    public async ValueTask<ConsulSessionRead> ReadSessionAsync(
        string id,
        ulong? waitIndex,
        CancellationToken cancellationToken
    )
    {
        EnsureSessionId(id);

        var (index, wait) = WaitParts(waitIndex);
        var requestPath = BuildPath("v1/session/info/", id, index, wait);
        var request = new ConsulRequest(HttpMethod.Get, requestPath, write: false)
        {
            Blocking = waitIndex is not null,
        };
        var info = ConsulJsonContext.Default.ConsulSessionArray;
        var (_, sessions, answerIndex) = await SendAsync(
                request,
                info,
                takesNotFound: false,
                takesConflict: false,
                cancellationToken
            )
            .ConfigureAwait(false);

        if (sessions is null || sessions.Length == 0)
        {
            return new ConsulSessionRead(null, answerIndex);
        }

        return new ConsulSessionRead(sessions[0], answerIndex);
    }

    /// <summary>
    /// Returns whether a verb of a transaction only reads, which is a get or a check.
    /// </summary>
    /// <param name="verb">The verb.</param>
    /// <returns>True when the verb changes nothing.</returns>
    private static bool IsReadOnly(string? verb) =>
        verb
            is ConsulTxnKv.Verbs.Get
                or ConsulTxnKv.Verbs.GetOrEmpty
                or ConsulTxnKv.Verbs.GetTree
                or ConsulTxnKv.Verbs.CheckIndex
                or ConsulTxnKv.Verbs.CheckSession
                or ConsulTxnKv.Verbs.CheckNotExists;

    /// <summary>
    /// Checks that the ID of a session is a GUID, so that it cannot change the path of a request.
    /// </summary>
    /// <param name="id">The ID.</param>
    /// <exception cref="ArgumentNullException">The ID is null.</exception>
    /// <exception cref="ArgumentException">The ID is not a GUID.</exception>
    private static void EnsureSessionId(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (!Guid.TryParseExact(id, "D", out _))
        {
            throw new ArgumentException("The ID of a session is a GUID.", nameof(id));
        }
    }

    /// <summary>
    /// Creates the failure of a transaction that holds more operations than the seam sends.
    /// </summary>
    /// <param name="count">The number of operations.</param>
    /// <returns>A limit-exceeded failure whose outcome is known, since nothing was sent.</returns>
    private static CoordinationException TooManyOperations(int count)
    {
        var reason = string.Create(
            CultureInfo.InvariantCulture,
            $"the transaction holds {count} operations, more than the {MaxOperations} that Consul accepts."
        );
        return LimitExceeded(reason, write: false);
    }

    /// <summary>
    /// Creates the failure of a request or an answer that passes one of the seam's limits.
    /// </summary>
    /// <param name="reason">What passed the limit, which follows the prefix of every failure.</param>
    /// <param name="write">True when the request writes and was sent, so it may have taken effect.</param>
    /// <returns>A limit-exceeded failure.</returns>
    private static CoordinationException LimitExceeded(string reason, bool write) =>
        new(CoordinationErrorCodes.LimitExceeded, write, ConsulFailures.FailedPrefix + reason);

    /// <summary>
    /// Builds the path of a request: the API's path and what follows it, such as a key's path, then each query part
    /// that is not null, in order, and last the datacenter when the settings name one, so that no request leaves it
    /// out.
    /// </summary>
    /// <param name="api">The API's path, such as <c>v1/kv/</c>.</param>
    /// <param name="tail">What follows the API's path, such as a key's path or a session's ID, or null.</param>
    /// <param name="parts">The query parts, each null when the request leaves it out.</param>
    /// <returns>The path, with its query.</returns>
    private string BuildPath(string api, string? tail, params ReadOnlySpan<string?> parts)
    {
        var builder = new StringBuilder(api);
        builder.Append(tail);
        var hasQuery = false;
        foreach (var part in parts)
        {
            if (part is not null)
            {
                AddPart(builder, part, ref hasQuery);
            }
        }

        AddDatacenter(builder, ref hasQuery);
        return builder.ToString();
    }

    /// <summary>
    /// Returns the query parts that make a read block, which are the index to wait after and how long to wait.
    /// </summary>
    /// <param name="waitIndex">The index after which Consul answers, raised to 1 when it is lower, or null.</param>
    /// <returns>The two parts, both null when the read does not block.</returns>
    private (string? Index, string? Wait) WaitParts(ulong? waitIndex)
    {
        if (waitIndex is not { } value)
        {
            return (null, null);
        }

        var index = Math.Max(value, 1UL);
        var indexText = index.ToString(CultureInfo.InvariantCulture);
        var milliseconds = (long)Settings.BlockingWait.TotalMilliseconds;
        var waitText = milliseconds.ToString(CultureInfo.InvariantCulture);
        return ("index=" + indexText, "wait=" + waitText + "ms");
    }

    /// <summary>
    /// Adds one part to the query of a path, after "?" for the first and after "&amp;" for each other.
    /// </summary>
    /// <param name="builder">The builder that holds the path.</param>
    /// <param name="part">The part.</param>
    /// <param name="hasQuery">True when the builder already holds a query, which this call sets.</param>
    private static void AddPart(StringBuilder builder, string part, ref bool hasQuery)
    {
        var separator = hasQuery ? '&' : '?';
        builder.Append(separator);
        builder.Append(part);
        hasQuery = true;
    }

    /// <summary>
    /// Adds the datacenter to the query of a path, when the settings name one.
    /// </summary>
    /// <param name="builder">The builder that holds the path.</param>
    /// <param name="hasQuery">True when the builder already holds a query, which this call may set.</param>
    private void AddDatacenter(StringBuilder builder, ref bool hasQuery)
    {
        if (string.IsNullOrEmpty(Settings.Datacenter))
        {
            return;
        }

        var escaped = Uri.EscapeDataString(Settings.Datacenter);
        AddPart(builder, "dc=" + escaped, ref hasQuery);
    }

    /// <summary>
    /// Sends a request and reads its answer, which the status, the body and the index describe.
    /// </summary>
    /// <typeparam name="T">The type of the body of an answer that holds one.</typeparam>
    /// <param name="request">The request.</param>
    /// <param name="info">The serialization metadata of the body.</param>
    /// <param name="takesNotFound">True when the request takes 404 as an answer, which has no body to read.</param>
    /// <param name="takesConflict">True when the request takes 409 as an answer, whose body is read.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>
    /// The status, which is 200, 404 or 409; the body, which is null for 404; and the index Consul reported, or 0.
    /// </returns>
    /// <exception cref="CoordinationException">The request failed or got an answer it does not take.</exception>
    private async ValueTask<(HttpStatusCode Status, T? Value, ulong Index)> SendAsync<T>(
        ConsulRequest request,
        JsonTypeInfo<T> info,
        bool takesNotFound,
        bool takesConflict,
        CancellationToken cancellationToken
    )
    {
        EnsureAllowed();

        if (request.Body.Length > MaxBodyBytes)
        {
            throw BodyTooLarge(request.Body.Length);
        }

        var uri = new Uri(Settings.Address, request.Path);
        using var message = new HttpRequestMessage(request.Method, uri);
        using var content = CreateContent(request);
        message.Content = content;
        if (Settings.Token is { } token)
        {
            message.Headers.TryAddWithoutValidation(TokenHeader, token);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(request.Blocking ? Settings.BlockingTimeout : Settings.RequestTimeout);

        // The answer holds no secret, so it is read into an array from the shared pool, which stays rented until the
        // answer is read.
        using var answer = new ConsulPooledBuffer();
        var limit = Math.Min(Settings.MaxResponseBytes, Array.MaxLength - 1);
        HttpStatusCode status;
        string? indexText = null;
        bool fits;
        try
        {
            using var response = await Transport
                .Client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            status = response.StatusCode;
            if (response.Headers.NonValidated.TryGetValues(IndexHeader, out var indexValues))
            {
                indexText = indexValues.ToString();
            }

            fits = await ReadBodyAsync(response.Content, answer, limit, timeout.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException exception)
            when (!cancellationToken.IsCancellationRequested)
        {
            throw ConsulFailures.Lost(exception, request.Write);
        }
        catch (IOException exception)
        {
            throw ConsulFailures.Lost(exception, request.Write);
        }
        catch (HttpRequestException exception)
        {
            throw ConsulFailures.IsNotSent(exception)
                ? ConsulFailures.NotSent(exception)
                : ConsulFailures.Lost(exception, request.Write);
        }

        if (!fits)
        {
            throw TooLarge(request.Write, limit);
        }

        var span = answer.WrittenMemory.Span;
        if (status == HttpStatusCode.OK || (takesConflict && status == HttpStatusCode.Conflict))
        {
            var index = ParseIndex(indexText, request.Write);
            var value = Deserialize(span, info, request.Write);
            return (status, value, index);
        }

        if (takesNotFound && status == HttpStatusCode.NotFound)
        {
            var index = ParseIndex(indexText, request.Write);
            return (status, default, index);
        }

        throw Fail(status, span, request.Write);
    }

    /// <summary>
    /// Writes a message as the JSON of a request's body.
    /// </summary>
    /// <typeparam name="T">The type of the message.</typeparam>
    /// <param name="destination">The buffer that the JSON is written to.</param>
    /// <param name="value">The message.</param>
    /// <param name="info">The serialization metadata of the message.</param>
    private static void WriteJson<T>(ConsulPooledBuffer destination, T value, JsonTypeInfo<T> info)
    {
        using var writer = new Utf8JsonWriter(destination);
        JsonSerializer.Serialize(writer, value, info);
    }

    /// <summary>
    /// Creates the content of a request, which carries one only when the request names a media type.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <returns>The content, or null when the request carries none.</returns>
    private static ReadOnlyMemoryContent? CreateContent(ConsulRequest request)
    {
        if (request.ContentType is null)
        {
            return null;
        }

        var content = new ReadOnlyMemoryContent(request.Body);
        content.Headers.ContentType = new MediaTypeHeaderValue(request.ContentType);
        return content;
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
        ConsulPooledBuffer destination,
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
    /// Creates the failure of a request whose body is longer than the seam sends.
    /// </summary>
    /// <param name="length">The length of the body, in bytes.</param>
    /// <returns>A limit-exceeded failure whose outcome is known, since nothing was sent.</returns>
    private static CoordinationException BodyTooLarge(int length)
    {
        var reason = string.Create(
            CultureInfo.InvariantCulture,
            $"the request carries {length} bytes, more than the {MaxBodyBytes} that Consul accepts."
        );
        return LimitExceeded(reason, write: false);
    }

    /// <summary>
    /// Creates the failure of an answer longer than the settings allow.
    /// </summary>
    /// <param name="write">True when the request writes, so it may have taken effect.</param>
    /// <param name="limit">The most bytes that the seam reads of an answer.</param>
    /// <returns>A limit-exceeded failure whose outcome is unknown for a write.</returns>
    private static CoordinationException TooLarge(bool write, int limit)
    {
        var reason = string.Create(
            CultureInfo.InvariantCulture,
            $"the answer is longer than the {limit} bytes that MaxResponseBytes allows."
        );
        return LimitExceeded(reason, write);
    }

    /// <summary>
    /// Refuses to send anything when the address is plain http to a remote host and the host did not allow it.
    /// </summary>
    /// <exception cref="CoordinationException">The address breaks the TLS rule.</exception>
    private void EnsureAllowed()
    {
        if (!IsAllowed)
        {
            throw new CoordinationException(
                CoordinationErrorCodes.Unsupported,
                false,
                ConsulAddress.UnencryptedMessage
            );
        }
    }

    /// <summary>
    /// Reads the index that Consul reported for an answer.
    /// </summary>
    /// <param name="text">The value of the index header, or null when the answer has none.</param>
    /// <param name="write">True when the request writes, so it may have taken effect.</param>
    /// <returns>The index, which is 0 when the answer has none.</returns>
    /// <exception cref="CoordinationException">The header is not an unsigned integer.</exception>
    private static ulong ParseIndex(string? text, bool write)
    {
        if (text is null)
        {
            return 0;
        }

        if (ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var index))
        {
            return index;
        }

        var invalid = new FormatException(
            "The " + IndexHeader + " header of the answer is not an index."
        );
        throw ConsulFailures.Lost(invalid, write);
    }

    /// <summary>
    /// Reads the body of an answer.
    /// </summary>
    /// <typeparam name="T">The type of the body.</typeparam>
    /// <param name="answer">The body.</param>
    /// <param name="info">The serialization metadata of the body.</param>
    /// <param name="write">True when the request writes, so it may have taken effect.</param>
    /// <returns>The body.</returns>
    /// <exception cref="CoordinationException">The body is not a message of the type, or is null.</exception>
    private static T Deserialize<T>(ReadOnlySpan<byte> answer, JsonTypeInfo<T> info, bool write)
    {
        T? value;
        try
        {
            value = JsonSerializer.Deserialize(answer, info);
        }
        catch (JsonException exception)
        {
            throw ConsulFailures.Lost(exception, write);
        }

        if (value is not null)
        {
            return value;
        }

        var noMessage = new JsonException("The Consul server answered with no message.");
        throw ConsulFailures.Lost(noMessage, write);
    }

    /// <summary>
    /// Creates the exception for an answer the request does not take.
    /// </summary>
    /// <param name="status">The status of the answer.</param>
    /// <param name="answer">The body of the answer.</param>
    /// <param name="write">True when the request writes, so it may have taken effect.</param>
    /// <returns>A failure by status, with the start of the answer's text.</returns>
    private static CoordinationException Fail(
        HttpStatusCode status,
        ReadOnlySpan<byte> answer,
        bool write
    )
    {
        var text = ReadText(answer);
        return ConsulFailures.FromStatus(status, text, write);
    }

    /// <summary>
    /// Reads the start of the plain text of a failed answer.
    /// </summary>
    /// <param name="answer">The body of the answer.</param>
    /// <returns>
    /// At most <see cref="MaxErrorTextLength"/> characters, or null when the body is empty or not UTF-8.
    /// </returns>
    private static string? ReadText(ReadOnlySpan<byte> answer)
    {
        if (answer.IsEmpty)
        {
            return null;
        }

        // Only the first MaxErrorTextLength characters are decoded, and a sequence that the answer cuts off at its
        // end is dropped.
        Span<char> characters = stackalloc char[MaxErrorTextLength];
        var status = Utf8.ToUtf16(
            answer,
            characters,
            out _,
            out var written,
            replaceInvalidSequences: false,
            isFinalBlock: false
        );
        if (status == OperationStatus.InvalidData)
        {
            return null;
        }

        return new string(characters[..written]);
    }
}
