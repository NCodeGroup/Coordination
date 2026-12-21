// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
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
    /// The most bytes that the first read of an answer asks room for, before any byte of the answer arrives.
    /// </summary>
    public const int FirstReadBytes = 16_384;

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

        var builder = new StringBuilder("v1/kv/");
        builder.Append(path);
        var hasQuery = false;
        if (read.Recurse)
        {
            AddPart(builder, "recurse", ref hasQuery);
        }

        if (read.Consistent)
        {
            AddPart(builder, "consistent", ref hasQuery);
        }

        if (read.WaitIndex is { } waitIndex)
        {
            var index = Math.Max(waitIndex, 1UL);
            var indexText = index.ToString(CultureInfo.InvariantCulture);
            AddPart(builder, "index=" + indexText, ref hasQuery);

            var milliseconds = (long)Settings.BlockingWait.TotalMilliseconds;
            var waitText = milliseconds.ToString(CultureInfo.InvariantCulture);
            AddPart(builder, "wait=" + waitText + "ms", ref hasQuery);
        }

        AddDatacenter(builder, ref hasQuery);

        var requestPath = builder.ToString();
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

        var builder = new StringBuilder("v1/kv/");
        builder.Append(prefix);
        var hasQuery = false;
        AddPart(builder, "keys", ref hasQuery);
        AddPart(builder, "separator=/", ref hasQuery);
        AddDatacenter(builder, ref hasQuery);

        var requestPath = builder.ToString();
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

        var builder = new StringBuilder("v1/kv/");
        builder.Append(path);
        var hasQuery = false;
        AddDatacenter(builder, ref hasQuery);

        var requestPath = builder.ToString();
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

        var builder = new StringBuilder("v1/kv/");
        builder.Append(path);
        var hasQuery = false;
        AddDatacenter(builder, ref hasQuery);

        var requestPath = builder.ToString();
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
        var builder = new StringBuilder("v1/status/leader");
        var hasQuery = false;
        AddDatacenter(builder, ref hasQuery);

        var requestPath = builder.ToString();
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
        var builder = new StringBuilder("v1/status/peers");
        var hasQuery = false;
        AddDatacenter(builder, ref hasQuery);

        var requestPath = builder.ToString();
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
        var carried = length.ToString(CultureInfo.InvariantCulture);
        var allowed = MaxBodyBytes.ToString(CultureInfo.InvariantCulture);
        var message =
            ConsulFailures.FailedPrefix
            + "the request carries "
            + carried
            + " bytes, more than the "
            + allowed
            + " that Consul accepts.";
        return new CoordinationException(CoordinationErrorCodes.LimitExceeded, false, message);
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
        var message =
            ConsulFailures.FailedPrefix
            + "the answer is longer than the "
            + allowed
            + " bytes that MaxResponseBytes allows.";
        return new CoordinationException(CoordinationErrorCodes.LimitExceeded, write, message);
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

        var strict = new UTF8Encoding(false, true);
        var decoder = strict.GetDecoder();
        var characters = new char[MaxErrorTextLength];
        try
        {
            decoder.Convert(answer, characters, false, out _, out var used, out _);
            return new string(characters, 0, used);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }
}
