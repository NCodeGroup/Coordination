// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace NCode.Coordination.Etcd.Records;

/// <summary>
/// Sizes the range of a page of a listing of records, and writes and reads the listing's continuation token.
/// </summary>
/// <remarks>
/// A page asks etcd for no more records than an answer of the largest records the provider writes holds within the
/// bytes the seam reads, so a page may hold fewer records than its limit and still carry a token. The token is the
/// text of the last key listed from the listing prefix's closing <c>/</c> on, so the prefix's own record, first in key
/// order, gives <c>/</c> and no token is empty. The next page starts at the first etcd key after the token's key.
/// </remarks>
// ADR-1049 rule 5.
internal static class EtcdRecordPages
{
    /// <summary>
    /// The most bytes that a range's answer holds besides its records: its header, <c>more</c> and <c>count</c>.
    /// </summary>
    public const int AnswerOverheadBytes = 1_024;

    /// <summary>
    /// The most bytes that one listed record takes in a range's answer: its etcd key and its envelope in Base64, and
    /// its other fields.
    /// </summary>
    public const int MaxListedRecordBytes =
        (4 * ((MaxKeyBytes + 2) / 3)) + (4 * ((MaxEnvelopeBytes + 2) / 3)) + MaxFieldBytes;

    /// <summary>
    /// The most bytes of an etcd key that the provider writes, as ADR-1049 rule 2 bounds it.
    /// </summary>
    private const int MaxKeyBytes = 2_048;

    /// <summary>
    /// The most bytes of a record's envelope: the version byte and the count of segments, 16 text segments of a kind
    /// letter, a 16-bit length and 768 UTF-8 bytes each, and a value of 65,536 bytes.
    /// </summary>
    private const int MaxEnvelopeBytes =
        2
        + (CoordinationKey.MaxSegments * (1 + 2 + (KeySegment.MaxTextLength * 3)))
        + CoordinationLimits.MaxValueLength;

    /// <summary>
    /// The most bytes of a listed record's fields in an answer besides its key and value: their names, quotes and
    /// separators, and its revisions, version and lease as decimal text.
    /// </summary>
    private const int MaxFieldBytes = 512;

    /// <summary>
    /// The separator that closes every key and so starts every token.
    /// </summary>
    private const byte Slash = (byte)'/';

    /// <summary>
    /// Gets the most records that the range of a page asks etcd for.
    /// </summary>
    /// <param name="pageLimit">The most records the page holds, at least 1.</param>
    /// <param name="maxResponseBytes">The most bytes that the seam reads of an answer.</param>
    /// <returns>
    /// <paramref name="pageLimit"/>, or fewer: as many records of <see cref="MaxListedRecordBytes"/> as fit in
    /// <paramref name="maxResponseBytes"/> less <see cref="AnswerOverheadBytes"/>, and at least 1.
    /// </returns>
    public static int LimitOf(int pageLimit, int maxResponseBytes)
    {
        var fit = (maxResponseBytes - AnswerOverheadBytes) / MaxListedRecordBytes;
        return Math.Clamp(fit, 1, pageLimit);
    }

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
