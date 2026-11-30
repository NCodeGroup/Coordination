// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Sockets;
using StackExchange.Redis;

namespace NCode.Coordination.Resp.Server;

// ADR-1054; PgTransport.IsLocalHost applies the same locality rule to PostgreSQL hosts.
/// <summary>
/// Refuses a RESP connection that is neither encrypted nor limited to the local machine, as the provider asks of every
/// connection the host doesn't allow without TLS.
/// </summary>
internal static class RespTransport
{
    /// <summary>
    /// The host name that always means the local machine.
    /// </summary>
    private const string LocalHostName = "localhost";

    /// <summary>
    /// The message that refuses a connection without TLS to an endpoint that isn't local.
    /// </summary>
    internal const string UnencryptedMessage =
        "The RESP provider's connection doesn't use TLS and names an endpoint that isn't local; set ssl=true in its configuration, or set RespProviderOptions.AllowUnencryptedConnections.";

    /// <summary>
    /// Returns whether an endpoint reaches only the local machine: <c>localhost</c>, a loopback address or a
    /// Unix-domain socket.
    /// </summary>
    /// <param name="endPoint">The endpoint of a RESP configuration.</param>
    /// <returns><see langword="true"/> when the endpoint reaches only the local machine.</returns>
    /// <exception cref="ArgumentNullException">The endpoint is null.</exception>
    internal static bool IsLocal(EndPoint endPoint)
    {
        ArgumentNullException.ThrowIfNull(endPoint);

        return endPoint switch
        {
            UnixDomainSocketEndPoint => true,
            IPEndPoint ip => IPAddress.IsLoopback(ip.Address),
            DnsEndPoint dns => string.Equals(
                dns.Host,
                LocalHostName,
                StringComparison.OrdinalIgnoreCase
            ) || (IPAddress.TryParse(dns.Host, out var address) && IPAddress.IsLoopback(address)),
            _ => false,
        };
    }

    /// <summary>
    /// Throws when a RESP configuration neither asks for TLS nor names only endpoints on the local machine, unless the
    /// host allows a connection without TLS.
    /// </summary>
    /// <param name="configuration">The configuration string that StackExchange.Redis parses.</param>
    /// <param name="allowUnencrypted">Whether the host allows a connection without TLS to any endpoint.</param>
    /// <exception cref="ArgumentNullException">The configuration is null.</exception>
    /// <exception cref="CoordinationException">
    /// The configuration doesn't use TLS and names an endpoint that isn't local, and the host doesn't allow it; its
    /// code is <see cref="CoordinationErrorCodes.Unsupported"/> and its outcome is known.
    /// </exception>
    internal static void Check(string configuration, bool allowUnencrypted)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        if (allowUnencrypted)
        {
            return;
        }

        var options = ConfigurationOptions.Parse(configuration);
        if (options.Ssl || options.EndPoints.All(IsLocal))
        {
            return;
        }

        throw new CoordinationException(
            CoordinationErrorCodes.Unsupported,
            false,
            UnencryptedMessage
        );
    }
}
