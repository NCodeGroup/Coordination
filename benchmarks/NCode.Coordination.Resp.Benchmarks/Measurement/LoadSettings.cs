// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Resp.Benchmarks.Measurement;

/// <summary>
/// The callers, the unmeasured warm-up and the measured window of one workload's run.
/// </summary>
/// <param name="Concurrency">The number of callers, each starting its next operation when its last one returns.</param>
/// <param name="Warmup">The time the callers run before the measured window starts, whose operations are not counted.</param>
/// <param name="Duration">The length of the measured window.</param>
internal sealed record LoadSettings(int Concurrency, TimeSpan Warmup, TimeSpan Duration);
