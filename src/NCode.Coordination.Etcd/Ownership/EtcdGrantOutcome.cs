// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Ownership;

/// <summary>
/// What an attempt to create a grant's key found.
/// </summary>
internal enum EtcdGrantOutcome
{
    /// <summary>
    /// The attempt created the key, so the caller holds the grant.
    /// </summary>
    Created,

    /// <summary>
    /// A grant of the same session holds the key.
    /// </summary>
    HeldBySession,

    /// <summary>
    /// Another holder's grant holds the key.
    /// </summary>
    Held,

    /// <summary>
    /// The session that the grant would be bound to has ended, so the attempt wrote nothing.
    /// </summary>
    SessionEnded,
}
