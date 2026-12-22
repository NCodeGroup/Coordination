// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics.CodeAnalysis;

namespace NCode.Coordination.Consul.Sessions;

/// <summary>
/// Reads the ID in Consul of a session from the session's id, which is its keyspace and that ID, and tells such an ID
/// from any other text.
/// </summary>
// ADR-1042 rule 1.
internal static class ConsulSessionIds
{
    /// <summary>
    /// The format of a session's ID in Consul: a GUID's 32 lowercase hex digits in groups joined by hyphens.
    /// </summary>
    private const string IdFormat = "D";

    /// <summary>
    /// Reads the ID in Consul of a session that an operation in a keyspace binds to or names.
    /// </summary>
    /// <param name="session">The session.</param>
    /// <param name="keyspace">The keyspace of the operation.</param>
    /// <param name="id">The session's ID in Consul, or null when the method returns false.</param>
    /// <returns>
    /// True when the session lives in the keyspace and its id is a GUID as Consul writes one; false for any other
    /// session, which the provider never issued there.
    /// </returns>
    /// <exception cref="ArgumentNullException">The session or the keyspace is null.</exception>
    public static bool TryParse(
        SessionId session,
        Keyspace keyspace,
        [NotNullWhen(true)] out string? id
    )
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(keyspace);

        id = null;
        var value = session.Value;
        if (!session.Keyspace.Equals(keyspace) || !IsId(value))
        {
            return false;
        }

        id = value;
        return true;
    }

    /// <summary>
    /// Returns whether a text is a session's ID as Consul writes one.
    /// </summary>
    /// <param name="value">The text, or null.</param>
    /// <returns>True for a GUID's 32 lowercase hex digits in groups joined by hyphens; otherwise false.</returns>
    public static bool IsId([NotNullWhen(true)] string? value)
    {
        if (!Guid.TryParseExact(value, IdFormat, out var guid))
        {
            return false;
        }

        var written = guid.ToString(IdFormat);

        return string.Equals(written, value, StringComparison.Ordinal);
    }
}
