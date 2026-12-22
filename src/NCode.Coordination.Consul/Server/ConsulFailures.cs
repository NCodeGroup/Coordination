// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Net;

namespace NCode.Coordination.Consul.Server;

/// <summary>
/// Classifies the failures of a request to Consul's HTTP API into coordination failures that say whether the request
/// may have taken effect.
/// </summary>
// ADR-1039 rule 4.
internal static class ConsulFailures
{
    /// <summary>
    /// The start of the message of every failure.
    /// </summary>
    public const string FailedPrefix = "The Consul request failed: ";

    /// <summary>
    /// Returns whether a request failed before any byte of it was sent.
    /// </summary>
    /// <param name="exception">The failure of the HTTP client.</param>
    /// <returns>True for a name resolution, connection or TLS error.</returns>
    /// <exception cref="ArgumentNullException">The exception is null.</exception>
    public static bool IsNotSent(HttpRequestException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception.HttpRequestError
            is HttpRequestError.NameResolutionError
                or HttpRequestError.ConnectionError
                or HttpRequestError.SecureConnectionError;
    }

    /// <summary>
    /// Creates the failure of a request that was not sent.
    /// </summary>
    /// <param name="inner">The failure of the HTTP client.</param>
    /// <returns>An unavailable failure whose outcome is known.</returns>
    /// <exception cref="ArgumentNullException">The exception is null.</exception>
    public static CoordinationException NotSent(Exception inner)
    {
        ArgumentNullException.ThrowIfNull(inner);

        return new CoordinationException(
            CoordinationErrorCodes.Unavailable,
            false,
            FailedPrefix + "it was not sent: " + inner.Message,
            inner
        );
    }

    /// <summary>
    /// Creates the failure of a request that got no answer.
    /// </summary>
    /// <param name="inner">The failure of the HTTP client, or the timeout.</param>
    /// <param name="write">True when the request writes, so it may have taken effect.</param>
    /// <returns>An unavailable failure whose outcome is unknown for a write.</returns>
    /// <exception cref="ArgumentNullException">The exception is null.</exception>
    public static CoordinationException Lost(Exception inner, bool write)
    {
        ArgumentNullException.ThrowIfNull(inner);

        return new CoordinationException(
            CoordinationErrorCodes.Unavailable,
            write,
            FailedPrefix + "it got no answer: " + inner.Message,
            inner
        );
    }

    /// <summary>
    /// Creates the failure of a request that Consul answered with a status the seam does not handle.
    /// </summary>
    /// <param name="status">The status of the answer.</param>
    /// <param name="text">The plain text of the answer, or null when it has none.</param>
    /// <param name="write">True when the request writes, so it may have taken effect.</param>
    /// <returns>
    /// An unsupported failure for 400, an access-denied failure for 403, a limit-exceeded failure for 413, an
    /// unavailable failure for 429, all known, and for any other status an unavailable failure whose outcome is unknown
    /// for a write.
    /// </returns>
    public static CoordinationException FromStatus(HttpStatusCode status, string? text, bool write)
    {
        var message = Describe(status, text);

        return status switch
        {
            HttpStatusCode.BadRequest => new CoordinationException(
                CoordinationErrorCodes.Unsupported,
                false,
                message
            ),
            HttpStatusCode.Forbidden => new CoordinationException(
                CoordinationErrorCodes.AccessDenied,
                false,
                message
            ),
            HttpStatusCode.RequestEntityTooLarge => new CoordinationException(
                CoordinationErrorCodes.LimitExceeded,
                false,
                message
            ),
            HttpStatusCode.TooManyRequests => new CoordinationException(
                CoordinationErrorCodes.Unavailable,
                false,
                message
            ),
            _ => new CoordinationException(CoordinationErrorCodes.Unavailable, write, message),
        };
    }

    /// <summary>
    /// Describes an answer of Consul that is a failure.
    /// </summary>
    /// <param name="status">The status of the answer.</param>
    /// <param name="text">The plain text of the answer, or null when it has none.</param>
    /// <returns>The message of the failure.</returns>
    public static string Describe(HttpStatusCode status, string? text)
    {
        var number = ((int)status).ToString(CultureInfo.InvariantCulture);

        if (string.IsNullOrEmpty(text))
        {
            return FailedPrefix + "the server answered " + number + ".";
        }

        return FailedPrefix + "the server answered " + number + ": " + text;
    }
}
