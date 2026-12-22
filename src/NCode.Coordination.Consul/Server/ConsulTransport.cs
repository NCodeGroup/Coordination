// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Security.Authentication;

namespace NCode.Coordination.Consul.Server;

/// <summary>
/// Holds the <see cref="HttpClient"/> the Consul seam sends its requests with, and disposes it only when it owns it.
/// </summary>
// ADR-1039 rule 6.
internal sealed class ConsulTransport : IDisposable
{
    /// <summary>
    /// Gets how long a pooled connection lives, so a request meets a changed DNS answer.
    /// </summary>
    public static TimeSpan PooledConnectionLifetime { get; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Initializes a new instance of the <see cref="ConsulTransport"/> class.
    /// </summary>
    /// <param name="client">The client that sends the requests.</param>
    /// <param name="ownsClient">True when the transport disposes the client.</param>
    private ConsulTransport(HttpClient client, bool ownsClient)
    {
        Client = client;
        OwnsClient = ownsClient;
    }

    /// <summary>
    /// Gets the client that sends the requests.
    /// </summary>
    public HttpClient Client { get; }

    /// <summary>
    /// Gets a value indicating whether this transport disposes the client.
    /// </summary>
    public bool OwnsClient { get; }

    /// <summary>
    /// Creates a transport that owns a client of its own, with no timeout: the seam times each request itself.
    /// </summary>
    /// <returns>The transport.</returns>
    public static ConsulTransport Create()
    {
        var handler = CreateHandler();
        return Create(handler);
    }

    /// <summary>
    /// Creates a transport that owns a client of its own over a handler, with no timeout: the seam times each request
    /// itself. Disposing the transport disposes the client and the handler.
    /// </summary>
    /// <param name="handler">The handler that the client sends its requests through.</param>
    /// <returns>The transport.</returns>
    /// <exception cref="ArgumentNullException">The handler is null.</exception>
    public static ConsulTransport Create(HttpMessageHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);

        var client = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        return new ConsulTransport(client, ownsClient: true);
    }

    /// <summary>
    /// Creates the handler of a client that the transport owns: it allows only TLS 1.2 and 1.3, follows no redirect,
    /// so a request goes only to the address the settings name, and its pooled connections live
    /// <see cref="PooledConnectionLifetime"/>.
    /// </summary>
    /// <returns>The handler.</returns>
    public static SocketsHttpHandler CreateHandler() =>
        new()
        {
            AllowAutoRedirect = false,
            PooledConnectionLifetime = PooledConnectionLifetime,
            SslOptions = { EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13 },
        };

    /// <summary>
    /// Creates a transport over the host's client, which it never disposes.
    /// </summary>
    /// <param name="client">The host's client.</param>
    /// <returns>The transport.</returns>
    /// <exception cref="ArgumentNullException">The client is null.</exception>
    public static ConsulTransport FromHostClient(HttpClient client)
    {
        ArgumentNullException.ThrowIfNull(client);

        return new ConsulTransport(client, ownsClient: false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (OwnsClient)
        {
            Client.Dispose();
        }
    }
}
