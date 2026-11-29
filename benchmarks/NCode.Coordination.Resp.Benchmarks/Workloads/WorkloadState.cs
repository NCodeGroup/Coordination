// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Resp.Benchmarks.Measurement;

namespace NCode.Coordination.Resp.Benchmarks.Workloads;

/// <summary>
/// Creates the keyspaces and lifetimes that the workloads keep their state under.
/// </summary>
internal static class WorkloadState
{
    /// <summary>
    /// The cluster that every benchmark keyspace belongs to.
    /// </summary>
    public const string Cluster = "benchmark";

    /// <summary>
    /// Gets how long a subscriber may go without a delivery before the workload stops waiting for the rest.
    /// </summary>
    public static TimeSpan DeliveryQuiet { get; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Gets the longest a workload waits for deliveries after the load ends.
    /// </summary>
    public static TimeSpan DeliveryLimit { get; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets the payload that every notification and every record carries.
    /// </summary>
    public static ReadOnlyMemory<byte> Payload { get; } = new byte[64];

    /// <summary>
    /// Creates a keyspace that no other run shares.
    /// </summary>
    /// <returns>A keyspace in the benchmark cluster with a random segment.</returns>
    public static Keyspace CreateKeyspace() => new(Cluster, Guid.NewGuid());

    /// <summary>
    /// Creates a time to live that outlasts the run, so the run's state expires after it.
    /// </summary>
    /// <param name="settings">The warm-up and measured window of the run.</param>
    /// <returns>A time to live of the warm-up, the window and one more minute.</returns>
    public static TimeToLive CreateTimeToLive(LoadSettings settings) =>
        new(settings.Warmup + settings.Duration + TimeSpan.FromMinutes(1));
}
