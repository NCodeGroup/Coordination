// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Benchmarks.Measurement;

namespace NCode.Coordination.Benchmarks.Workloads;

/// <summary>
/// A load the benchmark drives against the coordination primitives.
/// </summary>
internal interface IWorkload
{
    /// <summary>
    /// Gets the name the command line and the report know the workload by.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Runs the workload's load against the coordination the host's services resolve.
    /// </summary>
    /// <param name="services">The services of the started host.</param>
    /// <param name="settings">The callers, warm-up and measured window.</param>
    /// <param name="cancellationToken">The token that ends the run early.</param>
    /// <returns>What the run produced.</returns>
    ValueTask<WorkloadResult> RunAsync(
        IServiceProvider services,
        LoadSettings settings,
        CancellationToken cancellationToken
    );
}
