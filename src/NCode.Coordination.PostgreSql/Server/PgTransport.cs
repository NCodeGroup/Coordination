// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using Npgsql;

namespace NCode.Coordination.PostgreSql.Server;

// ADR-1054; RespTransport.IsLocal applies the same locality rule to RESP endpoints.
/// <summary>
/// Tells whether a PostgreSQL connection is encrypted or reaches only the local machine, as the provider asks of every
/// connection the host doesn't allow without TLS.
/// </summary>
internal static class PgTransport
{
    /// <summary>
    /// The host name that always means the local machine.
    /// </summary>
    private const string LocalHostName = "localhost";

    /// <summary>
    /// Returns whether a PostgreSQL host entry names the local machine: <c>localhost</c>, a loopback address or the
    /// directory of a Unix-domain socket, with or without a port.
    /// </summary>
    /// <param name="host">One entry of a connection string's <c>Host</c>.</param>
    /// <returns><see langword="true"/> when the entry reaches only the local machine.</returns>
    internal static bool IsLocalHost(string host)
    {
        ArgumentNullException.ThrowIfNull(host);

        var text = host.Trim();
        if (text.StartsWith('/'))
        {
            return true;
        }

        if (text.StartsWith('['))
        {
            var end = text.IndexOf(']', StringComparison.Ordinal);
            text = end < 0 ? text[1..] : text[1..end];
        }
        else
        {
            var colon = text.IndexOf(':', StringComparison.Ordinal);
            if (colon >= 0 && colon == text.LastIndexOf(':'))
            {
                text = text[..colon];
            }
        }

        return string.Equals(text, LocalHostName, StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(text, out var address) && IPAddress.IsLoopback(address));
    }

    /// <summary>
    /// Returns whether a connection string asks for TLS or names only hosts on the local machine.
    /// </summary>
    /// <param name="connectionString">The connection string of the provider's data source.</param>
    /// <returns>
    /// <see langword="true"/> when its <c>SSL Mode</c> is <c>Require</c>, <c>VerifyCA</c> or <c>VerifyFull</c>, or
    /// when it names at least one host and every host reaches only the local machine.
    /// </returns>
    /// <remarks>
    /// A connection string that names no host isn't protected, and the provider refuses it unless the host allows a
    /// connection without TLS: where it connects can't be told from its settings.
    /// </remarks>
    internal static bool IsProtected(NpgsqlConnectionStringBuilder connectionString)
    {
        ArgumentNullException.ThrowIfNull(connectionString);

        if (connectionString.SslMode is SslMode.Require or SslMode.VerifyCA or SslMode.VerifyFull)
        {
            return true;
        }

        var hosts = (connectionString.Host ?? string.Empty).Split(
            ',',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
        );

        return hosts.Length > 0 && hosts.All(IsLocalHost);
    }

    /// <summary>
    /// Returns whether the provider may connect: the host allows a connection without TLS, or the connection string
    /// asks for TLS or names only hosts on the local machine.
    /// </summary>
    /// <param name="connectionString">The connection string of the provider's data source.</param>
    /// <param name="allowUnencrypted">Whether the host allows a connection without TLS to any host.</param>
    /// <returns><see langword="true"/> when the provider may connect.</returns>
    /// <exception cref="ArgumentNullException">The connection string is null.</exception>
    internal static bool IsAllowed(
        NpgsqlConnectionStringBuilder connectionString,
        bool allowUnencrypted
    )
    {
        ArgumentNullException.ThrowIfNull(connectionString);

        return allowUnencrypted || IsProtected(connectionString);
    }
}
