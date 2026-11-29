// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Resp.Benchmarks.Measurement;

/// <summary>
/// What one workload's run produced.
/// </summary>
/// <param name="Load">The throughput and latency of the workload's measured window.</param>
/// <param name="Subscriber">The subscriber's counts, or <see langword="null"/> for a workload without a subscriber.</param>
internal sealed record WorkloadResult(LoadResult Load, SubscriberCounts? Subscriber);
