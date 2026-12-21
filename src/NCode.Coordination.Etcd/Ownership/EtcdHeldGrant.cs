// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Ownership;

/// <summary>
/// A grant that a caller holds: the key that holds it, its owner token and its fencing token.
/// </summary>
/// <param name="Name">The etcd key that holds the grant.</param>
/// <param name="Owner">The owner token that the grant gave its holder.</param>
/// <param name="FencingToken">The fencing token of the grant: the creation revision of its key.</param>
internal sealed record EtcdHeldGrant(byte[] Name, OwnerToken Owner, FencingToken FencingToken);
