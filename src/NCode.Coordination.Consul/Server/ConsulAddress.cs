// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;

namespace NCode.Coordination.Consul.Server;

/// <summary>
/// Checks the address of a Consul server and the rule that plain http goes only to the local host.
/// </summary>
// ADR-1039 rule 2 and ADR-1054.
internal static class ConsulAddress
{
    /// <summary>
    /// The message of the exception for an address that is not valid.
    /// </summary>
    public const string AddressMessage =
        "A Consul address is an absolute http or https URL with no user, path, query or fragment, such as https://consul.internal:8501.";

    /// <summary>
    /// The message of the failure for plain http to a host that is not local.
    /// </summary>
    public const string UnencryptedMessage =
        "The Consul address uses plain http to a host that isn't localhost, an address in 127.0.0.0/8 or ::1: use https, or set ConsulProviderOptions.AllowUnencryptedConnections to send requests without TLS.";

    /// <summary>
    /// The host name that always means the local machine.
    /// </summary>
    private const string LocalHostName = "localhost";

    /// <summary>
    /// Checks an address and normalizes it.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <param name="paramName">The name of the parameter that holds the address.</param>
    /// <returns>The address's scheme and authority, followed by "/".</returns>
    /// <exception cref="ArgumentNullException">The address is null.</exception>
    /// <exception cref="ArgumentException">
    /// The address is not absolute, is not http or https, or has a user, a path, a query or a fragment.
    /// </exception>
    public static Uri Check(Uri address, string paramName)
    {
        ArgumentNullException.ThrowIfNull(address, paramName);

        if (
            !address.IsAbsoluteUri
            || (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps)
            || address.AbsolutePath != "/"
            || address.UserInfo.Length != 0
            || address.Query.Length != 0
            || address.Fragment.Length != 0
        )
        {
            throw new ArgumentException(AddressMessage, paramName);
        }

        var authority = address.GetLeftPart(UriPartial.Authority);
        return new Uri(authority + "/");
    }

    // ADR-1054 rule 2; EtcdEndpoints.IsLocal applies the same rule.
    /// <summary>
    /// Determines whether an address is on the local host: its host is localhost or a loopback address.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns>
    /// True for localhost in any case, an address in 127.0.0.0/8, ::1, and an address in 127.0.0.0/8 mapped to IPv6,
    /// such as ::ffff:127.0.0.1.
    /// </returns>
    /// <exception cref="ArgumentNullException">The address is null.</exception>
    public static bool IsLocal(Uri address)
    {
        ArgumentNullException.ThrowIfNull(address);

        var host = address.IdnHost;
        return string.Equals(host, LocalHostName, StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip));
    }

    /// <summary>
    /// Determines whether requests may go out to the address.
    /// </summary>
    /// <param name="address">The checked address.</param>
    /// <param name="allowUnencrypted">Whether the options allow requests without TLS.</param>
    /// <returns>True when the options allow it, or when the address is https or local.</returns>
    /// <exception cref="ArgumentNullException">The address is null.</exception>
    public static bool IsAllowed(Uri address, bool allowUnencrypted)
    {
        ArgumentNullException.ThrowIfNull(address);

        return allowUnencrypted || address.Scheme == Uri.UriSchemeHttps || IsLocal(address);
    }
}
