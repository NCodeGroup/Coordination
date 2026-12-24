// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;

namespace NCode.Coordination.Benchmarks.Workloads;

/// <summary>
/// The workloads the harness can run, each of which a <c>--workload</c> argument selects by name.
/// </summary>
internal static class BenchmarkWorkloads
{
    /// <summary>
    /// Gets every workload the harness can run.
    /// </summary>
    public static ImmutableArray<IWorkload> All { get; } =
    [
        new OccurrenceWorkload(),
        new RecordSwapWorkload(keyspacePerWorker: false),
        new RecordSwapWorkload(keyspacePerWorker: true),
        new CounterWorkload(isSpread: false),
        new CounterWorkload(isSpread: true),
        new LeaseWorkload(),
        new NotificationWorkload(),
        new RecordWatchWorkload(keyspacePerWorker: false),
        new RecordWatchWorkload(keyspacePerWorker: true),
        new SetWorkload(isSpread: false),
        new SetWorkload(isSpread: true),
    ];

    /// <summary>
    /// Finds the workload that has the specified name.
    /// </summary>
    /// <param name="name">The name of the workload.</param>
    /// <returns>The workload, or <see langword="null"/> when none has the name.</returns>
    public static IWorkload? Find(string name) =>
        All.FirstOrDefault(workload => workload.Name == name);
}
