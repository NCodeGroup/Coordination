// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Server;

/// <summary>
/// The validated settings the Consul seam sends its requests with. It is a class, not a record, so that no generated
/// text member ever prints the token.
/// </summary>
/// <param name="address">The normalized address of the Consul agent.</param>
/// <param name="keyPrefix">The prefix of every key the provider writes.</param>
// ADR-1039 rules 2 and 6.
internal sealed class ConsulSettings(Uri address, string keyPrefix)
{
    /// <summary>
    /// The default largest answer, in bytes: 16 MiB.
    /// </summary>
    public const int DefaultMaxResponseBytes = 16_777_216;

    /// <summary>
    /// The default number of attempts of an operation that reads, then writes on a condition.
    /// </summary>
    public const int DefaultMaxConflictAttempts = 8;

    /// <summary>
    /// The default number of the most recent messages that a topic's key keeps.
    /// </summary>
    public const int DefaultMessagesPerTopic = 16;

    /// <summary>
    /// Gets the default time a request may take.
    /// </summary>
    public static TimeSpan DefaultRequestTimeout { get; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets the default time a blocking query waits for a change.
    /// </summary>
    public static TimeSpan DefaultBlockingWait { get; } = TimeSpan.FromSeconds(50);

    /// <summary>
    /// Gets the default time between two sweeps of the expiry layer.
    /// </summary>
    public static TimeSpan DefaultSweepInterval { get; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets the normalized address of the Consul agent.
    /// </summary>
    public Uri Address { get; } = address;

    /// <summary>
    /// Gets the prefix of every key the provider writes.
    /// </summary>
    public string KeyPrefix { get; } = keyPrefix;

    /// <summary>
    /// Gets the ACL token that every request carries, or null when requests carry none.
    /// </summary>
    public string? Token { get; init; }

    /// <summary>
    /// Gets the datacenter that every request but the agent's version request names, or null when requests name none.
    /// </summary>
    public string? Datacenter { get; init; }

    /// <summary>
    /// Gets the time a request may take, from its start to the end of its answer. A blocking query may take longer: up
    /// to <see cref="BlockingTimeout"/>, which is <see cref="BlockingWait"/>, plus a sixteenth of that, plus
    /// <see cref="RequestTimeout"/>.
    /// </summary>
    public TimeSpan RequestTimeout { get; init; } = DefaultRequestTimeout;

    /// <summary>
    /// Gets the largest answer the seam reads, in bytes of its body.
    /// </summary>
    public int MaxResponseBytes { get; init; } = DefaultMaxResponseBytes;

    /// <summary>
    /// Gets the number of times an operation that reads, then writes on a condition, tries before it gives up.
    /// </summary>
    public int MaxConflictAttempts { get; init; } = DefaultMaxConflictAttempts;

    /// <summary>
    /// Gets the number of the most recent messages that a topic's key keeps.
    /// </summary>
    public int MessagesPerTopic { get; init; } = DefaultMessagesPerTopic;

    /// <summary>
    /// Gets the time a blocking query waits for a change.
    /// </summary>
    public TimeSpan BlockingWait { get; init; } = DefaultBlockingWait;

    /// <summary>
    /// Gets the time between two sweeps of the expiry layer.
    /// </summary>
    public TimeSpan SweepInterval { get; init; } = DefaultSweepInterval;

    /// <summary>
    /// Gets a value indicating whether requests may go out without TLS to a host that is not local.
    /// </summary>
    public bool AllowUnencryptedConnections { get; init; }

    /// <summary>
    /// Gets the time a blocking query may take: its wait, the extra sixteenth that Consul adds as jitter, and the
    /// request timeout.
    /// </summary>
    public TimeSpan BlockingTimeout => BlockingWait + BlockingWait / 16 + RequestTimeout;
}
