// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Ownership;

/// <summary>
/// A grant to create: the key that holds it and its terms.
/// </summary>
/// <param name="Resource">The leased resource, semaphore or role, whose keyspace holds the grant.</param>
/// <param name="Name">The etcd key that holds the grant.</param>
/// <param name="Value">The value that the key holds, with the grant's owner token.</param>
/// <param name="Terms">The terms: a session that the grant is bound to, or its time to live.</param>
internal sealed record EtcdNewGrant(
    CoordinationKey Resource,
    byte[] Name,
    byte[] Value,
    LeaseTerms Terms
);
