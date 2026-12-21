// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Ownership;

/// <summary>
/// A request for a slot of a semaphore.
/// </summary>
/// <param name="Resource">The semaphore.</param>
/// <param name="Capacity">The capacity that the holders use, from 1 to the largest.</param>
/// <param name="Terms">The terms: a session that the grant is bound to, or its time to live.</param>
/// <param name="Owner">The owner token that a new grant gives its holder.</param>
internal sealed record EtcdSlotRequest(
    CoordinationKey Resource,
    int Capacity,
    LeaseTerms Terms,
    string Owner
);
