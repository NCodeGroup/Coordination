// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Benchmarks;

/// <summary>
/// The names of the workloads the harness runs, which a provider's benchmark lists and <c>--workload</c> selects.
/// </summary>
public static class BenchmarkWorkloadNames
{
    /// <summary>
    /// The name of the workload that records a new occurrence on every call.
    /// </summary>
    public const string Occurrence = "occurrence";

    /// <summary>
    /// The name of the workload that swaps a record of each worker's own, with every worker in one keyspace.
    /// </summary>
    public const string RecordSwap = "record-swap";

    /// <summary>
    /// The name of the workload that swaps a record of each worker's own, with each worker in a keyspace of its own.
    /// </summary>
    public const string RecordSwapSpread = "record-swap-spread";

    /// <summary>
    /// The name of the workload that increments one shared counter from every worker.
    /// </summary>
    public const string Counter = "counter";

    /// <summary>
    /// The name of the workload that increments one shared counter from every worker, the workers spread over several
    /// hosts.
    /// </summary>
    public const string CounterHosts = "counter-hosts";

    /// <summary>
    /// The name of the workload that acquires and releases a lease of each worker's own.
    /// </summary>
    public const string Lease = "lease";

    /// <summary>
    /// The name of the workload that publishes to one topic that a single subscriber reads.
    /// </summary>
    public const string Notification = "notification";

    /// <summary>
    /// The name of the workload that swaps records under one prefix that a single watcher reads.
    /// </summary>
    public const string RecordWatch = "record-watch";

    /// <summary>
    /// The name of the workload that swaps each caller's own record in a keyspace of its own, each keyspace with one watcher.
    /// </summary>
    public const string RecordWatchSpread = "record-watch-spread";

    /// <summary>
    /// The name of the workload that adds a member of each worker's own to one shared set from every worker.
    /// </summary>
    public const string SetAdd = "set-add";

    /// <summary>
    /// The name of the workload that adds a member of each worker's own to one shared set from every worker, the
    /// workers spread over several hosts.
    /// </summary>
    public const string SetAddHosts = "set-add-hosts";
}
