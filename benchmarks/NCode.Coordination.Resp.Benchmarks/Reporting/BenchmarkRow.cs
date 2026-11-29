// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Resp.Benchmarks.Measurement;

namespace NCode.Coordination.Resp.Benchmarks.Reporting;

/// <summary>
/// One workload's result on one server, a row of the report.
/// </summary>
/// <param name="Server">The name of the server the workload ran against.</param>
/// <param name="Workload">The name of the workload.</param>
/// <param name="Result">What the workload's run produced.</param>
internal sealed record BenchmarkRow(string Server, string Workload, WorkloadResult Result);
