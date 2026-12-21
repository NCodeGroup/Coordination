// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Ownership;

/// <summary>
/// The result of an attempt to create a grant's key: what it found, the revision of a created key and the key of the
/// grant that holds it.
/// </summary>
/// <param name="Outcome">What the attempt found.</param>
/// <param name="Revision">The revision at which the attempt created the key, or 0 when it created none.</param>
/// <param name="Holder">The key of the grant that holds it, for a key that was held; otherwise, null.</param>
internal sealed record EtcdGrantAttempt(
    EtcdGrantOutcome Outcome,
    long Revision,
    EtcdKeyValue? Holder
)
{
    /// <summary>
    /// Gets the result of an attempt whose session has ended.
    /// </summary>
    public static EtcdGrantAttempt SessionEnded { get; } =
        new(EtcdGrantOutcome.SessionEnded, 0, null);
}
