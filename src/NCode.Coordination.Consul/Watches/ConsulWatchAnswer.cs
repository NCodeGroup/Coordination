// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Server;

namespace NCode.Coordination.Consul.Watches;

/// <summary>
/// An answer of the loop of blocking reads that a watch takes, whose index differs from the last answer's.
/// </summary>
/// <param name="Read">The answer.</param>
/// <param name="Reset">
/// True when the answer's index is below the last answer's, as after Consul restores a snapshot, so what the watch
/// delivered may not lead to the answer.
/// </param>
// ADR-1043 rules 3 and 4.
internal sealed record ConsulWatchAnswer(ConsulKvRead Read, bool Reset);
