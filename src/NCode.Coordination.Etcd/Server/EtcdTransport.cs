// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// Holds the <see cref="HttpClient"/> the etcd seam sends its requests with, and disposes it only when it owns it.
/// </summary>
// ADR-1047 rule 2.
internal sealed class EtcdTransport : IDisposable
{
    /// <summary>
    /// Gets how long a pooled connection lives, so a request meets a changed DNS answer.
    /// </summary>
    public static TimeSpan PooledConnectionLifetime { get; } = TimeSpan.FromMinutes(2);

    private EtcdTransport(HttpClient client, bool ownsClient)
    {
        Client = client;
        OwnsClient = ownsClient;
    }

    /// <summary>
    /// Gets the client that sends the requests.
    /// </summary>
    public HttpClient Client { get; }

    /// <summary>
    /// Gets a value that says whether this transport disposes the client.
    /// </summary>
    public bool OwnsClient { get; }

    /// <summary>
    /// Creates a transport that owns a client of its own, with no timeout: the seam times each request itself.
    /// </summary>
    /// <returns>The transport.</returns>
    public static EtcdTransport Create()
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = PooledConnectionLifetime,
        };
        var client = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        return new EtcdTransport(client, ownsClient: true);
    }

    /// <summary>
    /// Creates a transport over the host's client, which it never disposes.
    /// </summary>
    /// <param name="client">The host's client.</param>
    /// <returns>The transport.</returns>
    /// <exception cref="ArgumentNullException">The client is null.</exception>
    public static EtcdTransport FromHostClient(HttpClient client)
    {
        ArgumentNullException.ThrowIfNull(client);

        return new EtcdTransport(client, ownsClient: false);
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
