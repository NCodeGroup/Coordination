// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Resp.Benchmarks.Measurement;

/// <summary>
/// What a subscriber saw while one workload ran.
/// </summary>
/// <param name="Sent">The number of messages or writes the run sent.</param>
/// <param name="Delivered">The number of those the subscriber delivered.</param>
/// <param name="Resyncs">The number of resyncs the subscriber received after its first item.</param>
internal sealed record SubscriberCounts(long Sent, long Delivered, long Resyncs);
