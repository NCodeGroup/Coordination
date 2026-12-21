// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Ownership;

/// <summary>
/// A free slot of a semaphore that an attempt to acquire a slot creates.
/// </summary>
/// <param name="Index">The index of the slot.</param>
/// <param name="Unchanged">The compare that holds while no slot changed since the attempt read them.</param>
/// <param name="SessionLease">The ID of the lease of the session that the grant is bound to, or 0 for none.</param>
internal sealed record EtcdFreeSlot(int Index, EtcdCompare Unchanged, long SessionLease);
