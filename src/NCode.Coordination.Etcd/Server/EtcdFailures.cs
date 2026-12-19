// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Net;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// Classifies the failures of a request to etcd's JSON gateway into coordination failures that say whether the request
/// may have taken effect.
/// </summary>
// ADR-1047 rule 5.
internal static class EtcdFailures
{
    /// <summary>
    /// The start of the message of every failure.
    /// </summary>
    public const string FailedPrefix = "The etcd request failed: ";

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
    /// Creates the failure of a request that etcd answered with a status the seam does not handle.
    /// </summary>
    /// <param name="status">The status of the answer.</param>
    /// <param name="body">The body of the answer, or null when it has none that parses.</param>
    /// <param name="write">True when the request writes, so it may have taken effect.</param>
    /// <returns>
    /// A limit-exceeded failure for 400, an access-denied failure for 401 and 403, an unavailable failure for 429, all
    /// known, and for any other status an unavailable failure whose outcome is unknown for a write.
    /// </returns>
    public static CoordinationException FromStatus(
        HttpStatusCode status,
        EtcdErrorResponse? body,
        bool write
    )
    {
        var message = Describe(status, body);

        return status switch
        {
            HttpStatusCode.BadRequest => new CoordinationException(
                CoordinationErrorCodes.LimitExceeded,
                false,
                message
            ),
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new CoordinationException(
                CoordinationErrorCodes.AccessDenied,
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
    /// Describes an answer of etcd that is a failure.
    /// </summary>
    /// <param name="status">The status of the answer.</param>
    /// <param name="body">The body of the answer, or null when it has none that parses.</param>
    /// <returns>The message of the failure.</returns>
    public static string Describe(HttpStatusCode status, EtcdErrorResponse? body)
    {
        var number = ((int)status).ToString(CultureInfo.InvariantCulture);

        if (body is null)
        {
            return FailedPrefix + "the server answered " + number + ".";
        }

        var code = body.Code.ToString(CultureInfo.InvariantCulture);

        return FailedPrefix
            + "the server answered "
            + number
            + " with code "
            + code
            + ": "
            + body.Message;
    }
}
