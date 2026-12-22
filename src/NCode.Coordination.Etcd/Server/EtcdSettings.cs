// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// The validated settings the etcd seam sends its requests with.
/// </summary>
/// <param name="Endpoints">The normalized endpoints of the etcd cluster.</param>
/// <param name="KeyPrefix">The prefix of every key the provider writes.</param>
// ADR-1048 rule 3.
internal sealed record EtcdSettings(ImmutableArray<Uri> Endpoints, string KeyPrefix)
{
    /// <summary>
    /// The default largest request, in bytes: etcd's own limit of 1.5 MiB.
    /// </summary>
    public const int DefaultMaxRequestBytes = 1_572_864;

    /// <summary>
    /// The default largest answer, in bytes: 16 MiB, room for many values of etcd's largest size in Base64.
    /// </summary>
    public const int DefaultMaxResponseBytes = 16_777_216;

    /// <summary>
    /// The default number of times an operation that reads, then writes on a condition, tries.
    /// </summary>
    public const int DefaultMaxConflictAttempts = 8;

    /// <summary>
    /// Gets the default time a request may take.
    /// </summary>
    public static TimeSpan DefaultRequestTimeout { get; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets the default time between two checks of a watch.
    /// </summary>
    public static TimeSpan DefaultWatchCheckInterval { get; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets the time a request may take, from its start to the end of its answer.
    /// </summary>
    public TimeSpan RequestTimeout { get; init; } = DefaultRequestTimeout;

    /// <summary>
    /// Gets the time between two checks of a watch, each of which reads whether the watch's stream delivered every
    /// change up to the last check's revision.
    /// </summary>
    // ADR-1051 rule 9.
    public TimeSpan WatchCheckInterval { get; init; } = DefaultWatchCheckInterval;

    /// <summary>
    /// Gets the largest request the seam sends, in bytes of keys and values.
    /// </summary>
    public int MaxRequestBytes { get; init; } = DefaultMaxRequestBytes;

    /// <summary>
    /// Gets the largest answer the seam reads, in bytes of its body.
    /// </summary>
    public int MaxResponseBytes { get; init; } = DefaultMaxResponseBytes;

    /// <summary>
    /// Gets the number of times an operation that reads, then writes on a condition, tries before it gives up.
    /// </summary>
    // ADR-1048 rule 4.
    public int MaxConflictAttempts { get; init; } = DefaultMaxConflictAttempts;

    /// <summary>
    /// Gets a value indicating whether requests may go out without TLS to a host that is not local.
    /// </summary>
    public bool AllowUnencryptedConnections { get; init; }
}
