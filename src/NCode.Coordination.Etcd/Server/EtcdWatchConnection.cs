// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// One open watch stream to one endpoint: the answer of one watch request, read one response at a time.
/// </summary>
/// <param name="response">The answer, whose status is 200 and which the connection disposes.</param>
/// <param name="body">The answer's body, which the connection disposes.</param>
/// <param name="endpoint">The index in the settings' endpoints of the endpoint that the stream reads from.</param>
/// <param name="maxResponseBytes">The most bytes of one response of the stream.</param>
/// <exception cref="ArgumentNullException">The answer or its body is null.</exception>
// ADR-1047 rule 3 and ADR-1051 rule 2.
internal sealed class EtcdWatchConnection(
    HttpResponseMessage response,
    Stream body,
    int endpoint,
    int maxResponseBytes
) : IDisposable
{
    /// <summary>
    /// The message of the failure of a stream that ended.
    /// </summary>
    public const string EndedMessage = EtcdFailures.FailedPrefix + "the watch's stream ended.";

    /// <summary>
    /// The message of the failure of a stream that etcd ended with an error.
    /// </summary>
    public const string ErrorMessage =
        EtcdFailures.FailedPrefix + "etcd ended the watch's stream with an error.";

    /// <summary>
    /// The message of the failure of a line of the stream that is no response.
    /// </summary>
    public const string NoResultMessage =
        "The etcd server wrote a line in the watch's stream that holds no result.";

    /// <summary>
    /// Reads one line of the stream.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <returns>The message that the line holds.</returns>
    /// <exception cref="CoordinationException">The line holds no message, which is unavailable.</exception>
    private static EtcdWatchMessage Deserialize(ReadOnlySpan<byte> line)
    {
        EtcdWatchMessage? message;
        try
        {
            message = JsonSerializer.Deserialize(line, EtcdJsonContext.Default.EtcdWatchMessage);
        }
        catch (JsonException exception)
        {
            throw EtcdFailures.Lost(exception, false);
        }

        return message ?? throw NoResult();
    }

    /// <summary>
    /// Creates the failure of a line of the stream that holds no response.
    /// </summary>
    /// <returns>An unavailable failure, whose outcome is known.</returns>
    private static CoordinationException NoResult()
    {
        var inner = new JsonException(NoResultMessage);
        return EtcdFailures.Lost(inner, false);
    }

    /// <summary>
    /// Gets the index in the settings' endpoints of the endpoint that the stream reads from.
    /// </summary>
    public int Endpoint { get; } = endpoint;

    /// <summary>
    /// Gets the answer, which the connection disposes.
    /// </summary>
    private HttpResponseMessage Response { get; } =
        response ?? throw new ArgumentNullException(nameof(response));

    /// <summary>
    /// Gets the answer's body, which the connection disposes.
    /// </summary>
    private Stream Body { get; } = body ?? throw new ArgumentNullException(nameof(body));

    /// <summary>
    /// Gets the reader of the body's lines.
    /// </summary>
    private EtcdLineReader Lines { get; } = new(body, maxResponseBytes);

    /// <summary>
    /// Reads the next response of the stream.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the read.</param>
    /// <returns>The response.</returns>
    /// <exception cref="CoordinationException">
    /// The stream ended, broke, or carried an error or a line that isn't a response, which is unavailable, or a line
    /// longer than <see cref="EtcdSettings.MaxResponseBytes"/>, which is limit-exceeded; a watch writes nothing, so the
    /// outcome is known.
    /// </exception>
    /// <exception cref="OperationCanceledException">The token is canceled.</exception>
    public async ValueTask<EtcdWatchResponse> ReadAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            ReadOnlyMemory<byte>? read;
            try
            {
                read = await Lines.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (IOException exception)
            {
                throw EtcdFailures.Lost(exception, false);
            }
            catch (InvalidDataException exception)
            {
                throw new CoordinationException(
                    CoordinationErrorCodes.LimitExceeded,
                    false,
                    EtcdFailures.FailedPrefix + exception.Message,
                    exception
                );
            }

            if (read is not { } line)
            {
                throw new CoordinationException(
                    CoordinationErrorCodes.Unavailable,
                    false,
                    EndedMessage
                );
            }

            if (line.IsEmpty)
            {
                continue;
            }

            var message = Deserialize(line.Span);
            if (message.Error is not null)
            {
                throw new CoordinationException(
                    CoordinationErrorCodes.Unavailable,
                    false,
                    ErrorMessage
                );
            }

            return message.Result ?? throw NoResult();
        }
    }

    /// <summary>
    /// Disposes the reader, the body and the answer, which ends the stream.
    /// </summary>
    public void Dispose()
    {
        Lines.Dispose();
        Body.Dispose();
        Response.Dispose();
    }
}
