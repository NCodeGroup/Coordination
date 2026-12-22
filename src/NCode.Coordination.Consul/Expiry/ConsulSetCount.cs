// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Values;

namespace NCode.Coordination.Consul.Expiry;

/// <summary>
/// A set's key as the sweep read it, whose count the sweep lowers when it deletes members of the set.
/// </summary>
/// <param name="Path">The path of the set's key.</param>
/// <param name="Index">The modify index that the read found.</param>
/// <param name="State">The state that the key held, whose count is the set's number of members.</param>
// ADR-1040 rule 9.
internal sealed record ConsulSetCount(string Path, ulong Index, ConsulState State);
