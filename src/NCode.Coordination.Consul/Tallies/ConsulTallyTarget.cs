// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Tallies;

/// <summary>
/// A key that a call writes: a counter, a sequence or a topic.
/// </summary>
/// <param name="Key">The coordination key.</param>
/// <param name="Path">The path of the key in Consul.</param>
internal sealed record ConsulTallyTarget(CoordinationKey Key, string Path);
