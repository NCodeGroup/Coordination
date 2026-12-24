// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Sequences;

/// <summary>
/// One call to add to a sequence.
/// </summary>
/// <param name="Key">The key of the sequence.</param>
/// <param name="Path">The path of the sequence's key.</param>
/// <param name="Amount">The amount to add.</param>
internal sealed record ConsulSequenceAdd(CoordinationKey Key, string Path, long Amount);
