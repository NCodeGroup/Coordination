// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;

namespace NCode.Coordination;

/// <summary>
/// The settings of the Consul provider. The address must be set.
/// </summary>
public sealed class ConsulProviderOptions
{
    /// <summary>
    /// Gets or sets the address of the Consul agent, an absolute http or https URL with no user, path, query or
    /// fragment, such as <c>https://consul.internal:8501</c>. It is required, also with the host's own
    /// <see cref="System.Net.Http.HttpClient"/>, since each request goes to an absolute URL of the agent. It is null by
    /// default.
    /// </summary>
    public Uri? Address { get; set; }

    /// <summary>
    /// Gets or sets the ACL token that every request carries: 1 to 256 printable ASCII characters with no space. It is
    /// null by default, for a datacenter that has no ACLs; an empty token is none.
    /// </summary>
    public string? Token { get; set; }

    /// <summary>
    /// Gets or sets the datacenter that every request but the agent's version request names: 1 to 64 letters, digits,
    /// '-' and '_'. It is null by default, and requests then go to the datacenter of the agent.
    /// </summary>
    public string? Datacenter { get; set; }

    /// <summary>
    /// Gets or sets the prefix of every key that the provider writes: up to 128 letters, digits, '-', '_', '.' and
    /// '/', in parts that each end in '/' and are neither empty, '.' nor '..'. It is <c>ncode-coordination/</c> by
    /// default.
    /// </summary>
    public string KeyPrefix { get; set; } = ConsulKeys.DefaultPrefix;

    /// <summary>
    /// Gets or sets a factory for the host's own <see cref="System.Net.Http.HttpClient"/>. When set, the provider
    /// sends its requests with that client, which must have an infinite <c>Timeout</c> or one longer than its longest
    /// request, and which the provider never disposes. When null, the provider creates a client of its own and
    /// disposes it.
    /// </summary>
    public Func<IServiceProvider, HttpClient>? HttpClient { get; set; }

    /// <summary>
    /// Gets or sets the profile that declares the consistency of the deployment, which the provider's startup probe
    /// checks as far as it can. It is <see cref="ConsulProfiles.Cluster"/> by default.
    /// </summary>
    public ConsulProfile Profile { get; set; } = ConsulProfiles.Cluster;

    /// <summary>
    /// Gets or sets a value indicating whether the provider may send requests without TLS to an address that isn't
    /// local: one other than <c>localhost</c>, an address in 127.0.0.0/8 or <c>::1</c>. It is false by default, and the
    /// provider's startup probe then fails the host's start when the address is plain http to such a host.
    /// </summary>
    public bool AllowUnencryptedConnections { get; set; }

    /// <summary>
    /// Gets or sets the longest that a request may take, from its start to the end of its answer. A read that waits for
    /// a change may take longer: up to 50 seconds, plus a sixteenth of that, plus <see cref="RequestTimeout"/>. It is
    /// at least one millisecond and less than one hour, and 10 seconds by default.
    /// </summary>
    public TimeSpan RequestTimeout { get; set; } = ConsulSettings.DefaultRequestTimeout;

    /// <summary>
    /// Gets or sets the largest answer that the provider reads, in bytes of its body; a longer one fails as
    /// <c>limit-exceeded</c>. It is at least 1,024, and 16,777,216 by default.
    /// </summary>
    public int MaxResponseBytes { get; set; } = ConsulSettings.DefaultMaxResponseBytes;

    /// <summary>
    /// Gets or sets the number of times an operation that reads, then writes on a condition, such as a counter's
    /// increment, tries when other writers change what it read; after the last it fails as <c>unavailable</c>, with
    /// nothing written. It is 1 to 100, and 8 by default.
    /// </summary>
    public int MaxConflictAttempts { get; set; } = ConsulSettings.DefaultMaxConflictAttempts;

    /// <summary>
    /// Gets or sets the number of the most recent messages that a topic's key keeps, so a subscriber that falls up to
    /// that many messages behind still receives each one; one further behind is told to resync. A publish writes them
    /// all again, at most 4,096 bytes of payload each. It is 1 to 64, and 16 by default.
    /// </summary>
    public int MessagesPerTopic { get; set; } = ConsulSettings.DefaultMessagesPerTopic;

    /// <summary>
    /// Gets or sets the time between two sweeps that delete the expired keys. Each sweep reads which keyspaces have
    /// held a key with a time to live and lists the expiry index of each, a request for each keyspace even when no key
    /// has expired; each key past its deadline then costs a read of its own, eight at once, and its delete shares a
    /// transaction with up to 31 others. It is at least one second and at most one hour, or
    /// <see cref="Timeout.InfiniteTimeSpan"/> to turn the sweep off, and 5 seconds by default.
    /// </summary>
    public TimeSpan SweepInterval { get; set; } = ConsulSettings.DefaultSweepInterval;
}
