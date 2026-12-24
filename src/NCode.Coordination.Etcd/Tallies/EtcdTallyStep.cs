// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Tallies;

/// <summary>
/// One addition to one tally.
/// </summary>
/// <param name="Key">The key of the tally.</param>
/// <param name="Amount">The amount to add, at least 1.</param>
/// <param name="Limit">
/// The count that the tally may reach: a call stops after the first of its steps that takes a tally past it.
/// </param>
/// <param name="TimeToLive">
/// How long the tally lasts when this step creates it, or <see langword="null"/> for a tally that never expires.
/// </param>
internal readonly record struct EtcdTallyStep(
    CoordinationKey Key,
    long Amount,
    long Limit,
    TimeToLive? TimeToLive
);
