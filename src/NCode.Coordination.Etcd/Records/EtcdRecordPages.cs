// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace NCode.Coordination.Etcd.Records;

/// <summary>
/// Writes and reads the continuation token of a listing of records.
/// </summary>
/// <remarks>
/// The token is the text of the last key listed from the listing prefix's closing <c>/</c> on, so the prefix's own
/// record, first in key order, gives <c>/</c> and no token is empty. The next page starts at the first etcd key after
/// the token's key.
/// </remarks>
// ADR-1049 rule 5.
internal static class EtcdRecordPages
{
    /// <summary>
    /// The separator that closes every key and so starts every token.
    /// </summary>
    private const byte Slash = (byte)'/';

    /// <summary>
    /// Writes the token that resumes a listing after a key.
    /// </summary>
    /// <param name="prefixKey">The etcd key of the listing prefix, which ends with <c>/</c>.</param>
    /// <param name="lastKey">The etcd key of the last record listed, which starts with <paramref name="prefixKey"/>.</param>
    /// <returns>The text of <paramref name="lastKey"/> from the prefix's closing <c>/</c> on.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="prefixKey"/> is empty, or <paramref name="lastKey"/> doesn't start with it.
    /// </exception>
    public static string TokenAfter(ReadOnlySpan<byte> prefixKey, ReadOnlySpan<byte> lastKey)
    {
        if (prefixKey.IsEmpty || !lastKey.StartsWith(prefixKey))
        {
            throw new ArgumentException(
                "The key is not below the listing prefix.",
                nameof(lastKey)
            );
        }

        return Encoding.ASCII.GetString(lastKey[(prefixKey.Length - 1)..]);
    }

    /// <summary>
    /// Reads a token into the etcd key that a listing resumes from.
    /// </summary>
    /// <param name="prefixKey">The etcd key of the listing prefix, which ends with <c>/</c>.</param>
    /// <param name="token">The token to read.</param>
    /// <param name="start">
    /// When the token is one <see cref="TokenAfter"/> writes, the first etcd key after the token's key; otherwise null.
    /// </param>
    /// <returns>True when the token is one <see cref="TokenAfter"/> writes.</returns>
    public static bool TryStartAfter(
        ReadOnlySpan<byte> prefixKey,
        string token,
        [NotNullWhen(true)] out byte[]? start
    )
    {
        start = null;
        if (prefixKey.IsEmpty || !IsToken(token))
        {
            return false;
        }

        var head = prefixKey[..^1];
        var bytes = new byte[head.Length + token.Length + 1];
        head.CopyTo(bytes);
        var tokenTarget = bytes.AsSpan(head.Length);
        Encoding.ASCII.GetBytes(token, tokenTarget);
        start = bytes;
        return true;
    }

    /// <summary>
    /// Tells whether a text is one that <see cref="TokenAfter"/> writes.
    /// </summary>
    /// <param name="token">The text to check.</param>
    /// <returns>True when the text is not empty, starts and ends with <c>/</c> and holds only key characters.</returns>
    private static bool IsToken(string token)
    {
        if (token.Length == 0 || token[0] != Slash || token[^1] != Slash)
        {
            return false;
        }

        foreach (var c in token)
        {
            var allowed =
                c is >= 'A' and <= 'Z'
                || c is >= 'a' and <= 'z'
                || c is >= '0' and <= '9'
                || c is '-' or '.' or '_' or '~' or '/';
            if (!allowed)
            {
                return false;
            }
        }

        return true;
    }
}
