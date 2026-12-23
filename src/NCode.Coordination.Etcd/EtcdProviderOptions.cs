// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Server;

namespace NCode.Coordination;

/// <summary>
/// The settings of the etcd provider. At least one endpoint must be set.
/// </summary>
public sealed class EtcdProviderOptions
{
    /// <summary>
    /// Gets the endpoints of the etcd cluster, each an absolute http or https URL with no user, path, query or
    /// fragment, such as <c>https://etcd-0.internal:2379</c>. At least one is required, also with the host's own
    /// <see cref="System.Net.Http.HttpClient"/>, since each request goes to an absolute URL of an endpoint. The
    /// provider sends a request to one endpoint, and moves the next request to the next one after a failure of the
    /// endpoint.
    /// </summary>
    public List<Uri> Endpoints { get; } = [];

    /// <summary>
    /// Gets or sets the name of the etcd user that the provider authenticates with. It is null by default, for a
    /// cluster that has no authentication; set it together with <see cref="Password"/>.
    /// </summary>
    public string? UserName { get; set; }

    /// <summary>
    /// Gets or sets the password of the etcd user that the provider authenticates with. It is null by default; set it
    /// together with <see cref="UserName"/>.
    /// </summary>
    public string? Password { get; set; }

    /// <summary>
    /// Gets or sets the prefix of every key that the provider writes: 1 to 128 letters, digits, '-', '_', '.' and
    /// '/', ending in '/'. It is <c>ncode-coordination/</c> by default.
    /// </summary>
    public string KeyPrefix { get; set; } = EtcdKeys.DefaultPrefix;

    /// <summary>
    /// Gets or sets a factory for the host's own <see cref="System.Net.Http.HttpClient"/>. When set, the provider
    /// sends its requests with that client, which must have an infinite <c>Timeout</c> and which the provider never
    /// disposes. When null, the provider creates a client of its own and disposes it.
    /// </summary>
    public Func<IServiceProvider, HttpClient>? HttpClient { get; set; }

    /// <summary>
    /// Gets or sets the profile that declares the consistency of the deployment, which the provider's startup probe
    /// checks as far as it can. It is <see cref="EtcdProfiles.Cluster"/> by default.
    /// </summary>
    public EtcdProfile Profile { get; set; } = EtcdProfiles.Cluster;

    /// <summary>
    /// Gets or sets a value indicating whether the provider may send requests without TLS to an endpoint that isn't
    /// local: one other than <c>localhost</c>, an address in 127.0.0.0/8 or <c>::1</c>. It is false by default, and the
    /// provider's startup probe then fails the host's start when an endpoint is plain http to such a host.
    /// </summary>
    public bool AllowUnencryptedConnections { get; set; }

    /// <summary>
    /// Gets or sets the longest that a request may take, from its start to the end of its answer. It is at least one
    /// millisecond and less than one hour, and 10 seconds by default.
    /// </summary>
    public TimeSpan RequestTimeout { get; set; } = EtcdSettings.DefaultRequestTimeout;

    /// <summary>
    /// Gets or sets the largest request that the provider sends, in bytes of keys and values. It is at least 1,024,
    /// and 1,572,864 by default, which is etcd's own limit of 1.5 MiB.
    /// </summary>
    public int MaxRequestBytes { get; set; } = EtcdSettings.DefaultMaxRequestBytes;

    /// <summary>
    /// Gets or sets the largest answer that the provider reads, in bytes of its body; a longer one fails as
    /// <c>limit-exceeded</c>. It is at least 1,024, and 16,777,216 by default.
    /// </summary>
    public int MaxResponseBytes { get; set; } = EtcdSettings.DefaultMaxResponseBytes;

    /// <summary>
    /// Gets or sets the number of times an operation that reads, then writes on a condition, such as adding to a set,
    /// tries when other writers change what it read; after the last it fails as <c>unavailable</c>, with nothing
    /// written. The writes of a counter or a sequence that lost three tries take turns with those of other provider
    /// instances, so a value of 3 or less turns that off. It is 1 to 100, and 8 by default.
    /// </summary>
    public int MaxConflictAttempts { get; set; } = EtcdSettings.DefaultMaxConflictAttempts;

    /// <summary>
    /// Gets or sets the time between two checks of each watch and subscription, each of which reads from the member
    /// that the watch's stream reads from whether the stream missed a change, and moves the stream to the next endpoint
    /// when the read fails or the stream missed one. It is at least one second and less than one hour, and 30 seconds
    /// by default.
    /// </summary>
    public TimeSpan WatchCheckInterval { get; set; } = EtcdSettings.DefaultWatchCheckInterval;
}
