// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using NCode.Coordination.Etcd.Keys;

namespace NCode.Coordination.Etcd.Sessions;

/// <summary>
/// Writes the id of a session from the ID of its etcd lease, and reads the lease back from an id.
/// </summary>
// ADR-1050 rule 1.
internal static class EtcdSessionIds
{
    /// <summary>
    /// The format of a lease's ID in a session id: 16 lowercase hex digits.
    /// </summary>
    private const string LeaseFormat = "x16";

    /// <summary>
    /// Writes the id of the session that a lease is.
    /// </summary>
    /// <param name="lease">The ID of the lease.</param>
    /// <returns>The ID as 16 lowercase hex digits.</returns>
    public static string Format(long lease) =>
        lease.ToString(LeaseFormat, CultureInfo.InvariantCulture);

    /// <summary>
    /// Creates the id of the session that a lease is, in a keyspace.
    /// </summary>
    /// <param name="keyspace">The keyspace of the session.</param>
    /// <param name="lease">The ID of the lease.</param>
    /// <returns>The session's id.</returns>
    /// <exception cref="ArgumentNullException">The keyspace is null.</exception>
    public static SessionId Create(Keyspace keyspace, long lease)
    {
        var id = Format(lease);

        return new SessionId(keyspace, id);
    }

    /// <summary>
    /// Reads the lease of a session that an operation in a keyspace binds to.
    /// </summary>
    /// <param name="session">The session.</param>
    /// <param name="keyspace">The keyspace of the operation.</param>
    /// <param name="lease">The ID of the session's lease, or 0 when the method returns false.</param>
    /// <returns>
    /// True when the session lives in the keyspace and its id is the ID of a lease as 16 lowercase hex digits, above
    /// 0; false for any other session, which the provider never issued there.
    /// </returns>
    /// <exception cref="ArgumentNullException">The session or the keyspace is null.</exception>
    public static bool TryParse(SessionId session, Keyspace keyspace, out long lease)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(keyspace);

        lease = 0;
        if (!session.Keyspace.Equals(keyspace) || !EtcdKeys.IsSessionId(session.Value))
        {
            return false;
        }

        var parsed = long.TryParse(
            session.Value,
            NumberStyles.AllowHexSpecifier,
            CultureInfo.InvariantCulture,
            out var value
        );
        if (!parsed || value <= 0)
        {
            return false;
        }

        lease = value;
        return true;
    }
}
