// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Tallies;

/// <summary>
/// The primitive whose counts a set of tallies keeps: counters or sequences.
/// </summary>
/// <param name="Tag">The tag of the primitive's keys: "_" and 1 or more lowercase letters.</param>
/// <param name="OverflowMessage">
/// The message of the failure of a call whose sum would pass <see cref="long.MaxValue"/>.
/// </param>
internal sealed record EtcdTallyKind(string Tag, string OverflowMessage);
