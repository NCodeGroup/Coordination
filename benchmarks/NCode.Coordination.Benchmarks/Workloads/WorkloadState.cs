// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Benchmarks.Measurement;

namespace NCode.Coordination.Benchmarks.Workloads;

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
    /// Gets the longest a workload waits for deliveries after the load ends, long enough for a subscriber that fell
    /// behind the load to catch up while the server sends it the changes it missed in batches.
    /// </summary>
    public static TimeSpan DeliveryLimit { get; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets how long the state of a workload outlasts the run of every workload on its server.
    /// </summary>
    private static TimeSpan ExpiryAllowance { get; } = TimeSpan.FromMinutes(1);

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
    /// Creates a time to live that outlasts the run of every workload on the server, so no workload's state expires
    /// while a later workload runs, and the run's state expires after it.
    /// </summary>
    /// <param name="settings">The warm-up and measured window of each workload.</param>
    /// <returns>
    /// A time to live of a workload's warm-up, window and longest wait for deliveries once for each workload of the
    /// harness, and one more minute.
    /// </returns>
    public static TimeToLive CreateTimeToLive(LoadSettings settings) =>
        new(
            (settings.Warmup + settings.Duration + DeliveryLimit) * BenchmarkWorkloads.All.Length
                + ExpiryAllowance
        );
}
