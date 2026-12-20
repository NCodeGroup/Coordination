// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// Checks the endpoints of an etcd cluster and the rule that plain http goes only to the local host.
/// </summary>
// ADR-1047 rule 2 and ADR-1054.
internal static class EtcdEndpoints
{
    /// <summary>
    /// The message of the exception for an endpoint that is not valid.
    /// </summary>
    public const string EndpointMessage =
        "An etcd endpoint is an absolute http or https URL with no user, path, query or fragment, such as https://etcd-0.internal:2379.";

    /// <summary>
    /// The message of the failure for plain http to a host that is not local.
    /// </summary>
    public const string UnencryptedMessage =
        "An etcd endpoint uses plain http to a host that isn't localhost, an address in 127.0.0.0/8 or ::1: use https, or set EtcdProviderOptions.AllowUnencryptedConnections to send requests without TLS.";

    /// <summary>
    /// The host name that always means the local machine.
    /// </summary>
    private const string LocalHostName = "localhost";

    /// <summary>
    /// Checks an endpoint and normalizes it.
    /// </summary>
    /// <param name="endpoint">The endpoint.</param>
    /// <param name="paramName">The name of the parameter that holds the endpoint.</param>
    /// <returns>The endpoint's scheme and authority, followed by "/".</returns>
    /// <exception cref="ArgumentNullException">The endpoint is null.</exception>
    /// <exception cref="ArgumentException">
    /// The endpoint is not absolute, is not http or https, or has a user, a path, a query or a fragment.
    /// </exception>
    public static Uri Check(Uri endpoint, string paramName)
    {
        ArgumentNullException.ThrowIfNull(endpoint, paramName);

        if (
            !endpoint.IsAbsoluteUri
            || (endpoint.Scheme != Uri.UriSchemeHttp && endpoint.Scheme != Uri.UriSchemeHttps)
            || endpoint.AbsolutePath != "/"
            || endpoint.UserInfo.Length != 0
            || endpoint.Query.Length != 0
            || endpoint.Fragment.Length != 0
        )
        {
            throw new ArgumentException(EndpointMessage, paramName);
        }

        var authority = endpoint.GetLeftPart(UriPartial.Authority);
        return new Uri(authority + "/");
    }

    // ADR-1054 rule 2; RespTransport.IsLocal and PgTransport.IsLocalHost apply the same rule.
    /// <summary>
    /// Determines whether an endpoint is on the local host: its host is localhost or a loopback address.
    /// </summary>
    /// <param name="endpoint">The endpoint.</param>
    /// <returns>True for localhost in any case, an address in 127.0.0.0/8 and ::1.</returns>
    /// <exception cref="ArgumentNullException">The endpoint is null.</exception>
    public static bool IsLocal(Uri endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        var host = endpoint.IdnHost;
        return string.Equals(host, LocalHostName, StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address));
    }

    /// <summary>
    /// Determines whether requests may go out to the endpoints.
    /// </summary>
    /// <param name="endpoints">The checked endpoints.</param>
    /// <param name="allowUnencrypted">Whether the options allow requests without TLS.</param>
    /// <returns>True when the options allow it, or when every endpoint is https or local.</returns>
    /// <exception cref="ArgumentNullException">The endpoints are null.</exception>
    public static bool IsAllowed(IReadOnlyList<Uri> endpoints, bool allowUnencrypted)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return allowUnencrypted
            || endpoints.All(endpoint =>
                endpoint.Scheme == Uri.UriSchemeHttps || IsLocal(endpoint)
            );
    }
}
