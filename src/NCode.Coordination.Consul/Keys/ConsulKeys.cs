// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Buffers;
using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace NCode.Coordination.Consul.Keys;

/// <summary>
/// Encodes keyspaces and keys as Consul key paths under one configured prefix, so the keys of one keyspace, of one
/// primitive and of one key prefix each form a contiguous range.
/// </summary>
/// <remarks>
/// A key path is the prefix, the cluster and each keyspace segment, a primitive's tag and each key segment, every part
/// followed by "/". A segment is escaped so it holds no "/", which keeps one key's paths from falling in another's
/// range.
/// </remarks>
// ADR-1041 rules 1, 2 and 7.
internal sealed partial class ConsulKeys
{
    /// <summary>
    /// The key prefix when the options set none.
    /// </summary>
    public const string DefaultPrefix = "ncode-coordination/";

    // ADR-1041 rule 1 gives each primitive its tag. A tag that no code uses yet is reserved for its primitive's story,
    // so that no two primitives ever share one.
    /// <summary>
    /// The tag of the records of a keyspace.
    /// </summary>
    public const string Records = "_r";

    /// <summary>
    /// The tag of the occurrences of a keyspace.
    /// </summary>
    public const string Occurrences = "_o";

    /// <summary>
    /// The tag of the counters of a keyspace.
    /// </summary>
    public const string Counters = "_c";

    /// <summary>
    /// The tag of the sequences of a keyspace.
    /// </summary>
    public const string Sequences = "_q";

    /// <summary>
    /// The tag of the sets of a keyspace.
    /// </summary>
    public const string Sets = "_s";

    /// <summary>
    /// The tag of the leases of a keyspace.
    /// </summary>
    public const string Leases = "_l";

    /// <summary>
    /// The tag of the semaphores of a keyspace.
    /// </summary>
    public const string Semaphores = "_m";

    /// <summary>
    /// The tag of the elections of a keyspace.
    /// </summary>
    public const string Elections = "_e";

    /// <summary>
    /// The tag of the claims of a keyspace.
    /// </summary>
    public const string Claims = "_k";

    /// <summary>
    /// The tag of the groups of a keyspace.
    /// </summary>
    public const string Groups = "_g";

    /// <summary>
    /// The tag of the topics of a keyspace.
    /// </summary>
    public const string Topics = "_n";

    /// <summary>
    /// The tag of the sessions of a keyspace.
    /// </summary>
    public const string Sessions = "_a";

    /// <summary>
    /// The tag of the expiry layer: its registry under the prefix and its buckets under a keyspace.
    /// </summary>
    public const string Expiry = "_x";

    /// <summary>
    /// The longest key prefix, in characters.
    /// </summary>
    public const int MaxPrefixLength = 128;

    /// <summary>
    /// The message of the failure when a name in a key path, such as a session's ID, is not valid.
    /// </summary>
    public const string NameMessage =
        "A name in a key path is 1 or more lowercase letters, digits and '-'.";

    /// <summary>
    /// The longest escaped text, in characters, that a segment keeps as text before it is replaced by its digest.
    /// </summary>
    private const int MaxEscapedLength = 64;

    /// <summary>
    /// The most UTF-8 bytes of a text segment: 3 for each of its UTF-16 characters.
    /// </summary>
    private const int MaxTextBytes = KeySegment.MaxTextLength * 3;

    /// <summary>
    /// The most UTF-8 bytes of a path that <see cref="Digest"/> encodes on the stack; a longer path is encoded into a
    /// rented array.
    /// </summary>
    private const int DigestStackBytes = 256;

    /// <summary>
    /// The letter that starts the part of a key path that holds the key's partition depth.
    /// </summary>
    private const char DepthMark = 'p';

    /// <summary>
    /// The part, and its "/", that follows the prefix in the key paths that a startup probe writes.
    /// </summary>
    private const string ProbePart = "_probe/";

    /// <summary>
    /// The part, and its "/", that follows a key's path in the paths of the key's members.
    /// </summary>
    private const string MemberMark = "_/";

    /// <summary>
    /// The hex digits that an escaped byte is written with, indexed by the value of each half of the byte.
    /// </summary>
    private const string HexDigits = "0123456789ABCDEF";

    /// <summary>
    /// Gets the message of the exception for a key prefix that is not valid.
    /// </summary>
    public static string PrefixMessage { get; } =
        string.Create(
            CultureInfo.InvariantCulture,
            $"A key prefix is up to {MaxPrefixLength} letters, digits, '-', '_', '.' and '/', in parts that each end in '/' and are neither empty, '.' nor '..'."
        );

    /// <summary>
    /// Gets the pattern of a valid key prefix: one or more parts of letters, digits, '-', '_' and '.', each followed
    /// by "/", none of them "." or "..". <see cref="IsValidPrefix"/> checks the length.
    /// </summary>
    [GeneratedRegex(@"^(?:(?!\.\.?/)[A-Za-z0-9._-]+/)+\z")]
    private static partial Regex PrefixPattern { get; }

    /// <summary>
    /// Gets the pattern of a valid primitive tag: "_" and 1 or more lowercase letters.
    /// </summary>
    [GeneratedRegex(@"^_[a-z]+\z")]
    private static partial Regex TagPattern { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="ConsulKeys"/> class.
    /// </summary>
    /// <param name="prefix">
    /// The key prefix: up to 128 letters, digits, '-', '_', '.' and '/', in parts that each end in '/' and are neither
    /// empty, '.' nor '..'.
    /// </param>
    /// <exception cref="ArgumentNullException">The prefix is null.</exception>
    /// <exception cref="ArgumentException">The prefix is not valid.</exception>
    public ConsulKeys(string prefix)
    {
        ArgumentNullException.ThrowIfNull(prefix);

        if (!IsValidPrefix(prefix))
        {
            throw new ArgumentException(PrefixMessage, nameof(prefix));
        }

        Prefix = prefix;
    }

    /// <summary>
    /// Gets the key prefix every key path starts with.
    /// </summary>
    public string Prefix { get; }

    /// <summary>
    /// Gets the path under which the expiry layer registers each keyspace: the prefix, "_x" and a "/".
    /// </summary>
    public string ExpiryRegistry => Prefix + Expiry + "/";

    /// <summary>
    /// Determines whether a text is a valid key prefix.
    /// </summary>
    /// <param name="prefix">The text.</param>
    /// <returns>
    /// True for up to 128 letters, digits, '-', '_', '.' and '/' in parts that each end in '/' and are neither empty,
    /// '.' nor '..'.
    /// </returns>
    public static bool IsValidPrefix(string? prefix) =>
        prefix is not null && prefix.Length <= MaxPrefixLength && PrefixPattern.IsMatch(prefix);

    /// <summary>
    /// Returns the start of every key path of a keyspace.
    /// </summary>
    /// <param name="keyspace">The keyspace.</param>
    /// <returns>The prefix, the cluster and each encoded segment, each followed by "/".</returns>
    /// <exception cref="ArgumentNullException">The keyspace is null.</exception>
    public string ForKeyspace(Keyspace keyspace)
    {
        ArgumentNullException.ThrowIfNull(keyspace);

        var path = new StringBuilder();
        WriteKeyspace(path, keyspace);

        return path.ToString();
    }

    /// <summary>
    /// Returns the start of every key path of one primitive in a keyspace.
    /// </summary>
    /// <param name="keyspace">The keyspace.</param>
    /// <param name="tag">The primitive's tag: "_" and 1 or more lowercase letters.</param>
    /// <returns>The keyspace's start, the tag and a "/".</returns>
    /// <exception cref="ArgumentNullException">The keyspace or the tag is null.</exception>
    /// <exception cref="ArgumentException">The tag is not valid.</exception>
    public string ForPrimitive(Keyspace keyspace, string tag)
    {
        ArgumentNullException.ThrowIfNull(keyspace);
        ValidateTag(tag);

        var path = new StringBuilder();
        WriteKeyspace(path, keyspace);
        WritePart(path, tag);

        return path.ToString();
    }

    /// <summary>
    /// Returns the key path of one key, or the start of the paths under it.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="tag">The primitive's tag: "_" and 1 or more lowercase letters.</param>
    /// <returns>
    /// The primitive's start and each encoded key segment, each followed by "/", and, for a partition depth above 0,
    /// "p" and the depth, followed by "/".
    /// </returns>
    /// <exception cref="ArgumentNullException">The key or the tag is null.</exception>
    /// <exception cref="ArgumentException">The tag is not valid.</exception>
    public string ForKey(CoordinationKey key, string tag)
    {
        ArgumentNullException.ThrowIfNull(key);
        ValidateTag(tag);

        var path = new StringBuilder();
        WriteKey(path, key, tag);

        return path.ToString();
    }

    /// <summary>
    /// Returns the start of the paths of the keys that a primitive keeps under a key, such as a set's members.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="tag">The primitive's tag: "_" and 1 or more lowercase letters.</param>
    /// <returns>The key's path and "_".</returns>
    /// <exception cref="ArgumentNullException">The key or the tag is null.</exception>
    /// <exception cref="ArgumentException">The tag is not valid.</exception>
    public string ForOwnKeys(CoordinationKey key, string tag)
    {
        var path = ForKey(key, tag);

        return path + "_";
    }

    /// <summary>
    /// Returns the path of one of the keys that a primitive keeps under a key, such as a semaphore's slot.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="tag">The primitive's tag: "_" and 1 or more lowercase letters.</param>
    /// <param name="name">The name of the kept key: 1 or more lowercase letters, digits and '-'.</param>
    /// <returns>The start of the key's own keys, the name and a "/".</returns>
    /// <exception cref="ArgumentNullException">The key, the tag or the name is null.</exception>
    /// <exception cref="ArgumentException">The tag or the name is not valid.</exception>
    public string ForOwnKey(CoordinationKey key, string tag, string name)
    {
        CheckName(name, nameof(name));

        var own = ForOwnKeys(key, tag);

        return own + name + "/";
    }

    /// <summary>
    /// Returns the path of a session's marker key, which the session holds while it lives.
    /// </summary>
    /// <param name="keyspace">The keyspace of the session.</param>
    /// <param name="id">The session's ID in Consul: 1 or more lowercase letters, digits and '-'.</param>
    /// <returns>The start of the keyspace's sessions, the ID and a "/".</returns>
    /// <exception cref="ArgumentNullException">The keyspace or the ID is null.</exception>
    /// <exception cref="ArgumentException">The ID is not valid.</exception>
    public string ForSession(Keyspace keyspace, string id)
    {
        CheckName(id, nameof(id));

        var sessions = ForPrimitive(keyspace, Sessions);

        return sessions + id + "/";
    }

    /// <summary>
    /// Returns the start of the paths of a key's members, such as a set's.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="tag">The primitive's tag: "_" and 1 or more lowercase letters.</param>
    /// <returns>The key's path and "_/".</returns>
    /// <exception cref="ArgumentNullException">The key or the tag is null.</exception>
    /// <exception cref="ArgumentException">The tag is not valid.</exception>
    public string ForMembers(CoordinationKey key, string tag)
    {
        var path = ForKey(key, tag);

        return path + MemberMark;
    }

    /// <summary>
    /// Returns the path of one of a key's members, such as a set's.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="tag">The primitive's tag: "_" and 1 or more lowercase letters.</param>
    /// <param name="member">The member.</param>
    /// <returns>The start of the key's members, the encoded member and a "/".</returns>
    /// <exception cref="ArgumentNullException">The key, the tag or the member is null.</exception>
    /// <exception cref="ArgumentException">The tag is not valid.</exception>
    public string ForMember(CoordinationKey key, string tag, KeySegment member)
    {
        ArgumentNullException.ThrowIfNull(member);

        var members = ForMembers(key, tag);
        var encoded = EncodeSegment(member);

        return members + encoded + "/";
    }

    /// <summary>
    /// Returns the path of the set whose member a path names.
    /// </summary>
    /// <param name="keyspacePath">The keyspace's path, as the key encoding returns it.</param>
    /// <param name="memberPath">The path, which for a set's member is the path the key encoding returns for it.</param>
    /// <returns>The set's path, or null when the path names no member of a set of the keyspace.</returns>
    /// <exception cref="ArgumentNullException">The keyspace's path or the path is null.</exception>
    public static string? SetOfMember(string keyspacePath, string memberPath)
    {
        ArgumentNullException.ThrowIfNull(keyspacePath);
        ArgumentNullException.ThrowIfNull(memberPath);

        var sets = keyspacePath + Sets + "/";
        if (!memberPath.StartsWith(sets, StringComparison.Ordinal) || !memberPath.EndsWith('/'))
        {
            return null;
        }

        // A member's path is its set's path, "_/", one encoded segment and a "/": no encoded segment holds a "/" or
        // starts with "_", so the last "_/" before the segment ends the set's path.
        var segmentStart = memberPath.LastIndexOf('/', memberPath.Length - 2) + 1;
        var setEnd = segmentStart - MemberMark.Length;
        if (
            segmentStart >= memberPath.Length - 1
            || setEnd <= sets.Length
            || memberPath[setEnd - 1] != '/'
            || string.CompareOrdinal(memberPath, setEnd, MemberMark, 0, MemberMark.Length) != 0
        )
        {
            return null;
        }

        return memberPath[..setEnd];
    }

    /// <summary>
    /// Returns the start of the key paths that one startup probe writes.
    /// </summary>
    /// <param name="token">The probe's token: 1 or more lowercase hex digits.</param>
    /// <returns>The prefix, "_probe/", the token and a "/".</returns>
    /// <exception cref="ArgumentNullException">The token is null.</exception>
    /// <exception cref="ArgumentException">
    /// The token is empty or has a character that is not a lowercase hex digit.
    /// </exception>
    public string ForProbe(string token)
    {
        ArgumentException.ThrowIfNullOrEmpty(token);

        foreach (var character in token)
        {
            if (character is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                throw new ArgumentException(
                    $"'{token}' is not a probe token: use 1 or more lowercase hex digits.",
                    nameof(token)
                );
            }
        }

        return Prefix + ProbePart + token + "/";
    }

    /// <summary>
    /// Returns the path under which the expiry layer registers one keyspace.
    /// </summary>
    /// <param name="keyspacePath">The keyspace's path, as <see cref="ForKeyspace"/> returns it.</param>
    /// <returns>The registry's path, the digest of the keyspace's path and a "/".</returns>
    /// <exception cref="ArgumentNullException">The keyspace's path is null.</exception>
    public string ForRegistration(string keyspacePath)
    {
        var digest = Digest(keyspacePath);

        return ExpiryRegistry + digest + "/";
    }

    /// <summary>
    /// Returns the start of the expiry buckets of a keyspace.
    /// </summary>
    /// <param name="keyspacePath">The keyspace's path, as <see cref="ForKeyspace"/> returns it.</param>
    /// <returns>The keyspace's path, "_x" and a "/".</returns>
    /// <exception cref="ArgumentNullException">The keyspace's path is null.</exception>
    public static string ForExpiryBuckets(string keyspacePath)
    {
        ArgumentNullException.ThrowIfNull(keyspacePath);

        return keyspacePath + Expiry + "/";
    }

    /// <summary>
    /// Returns the start of the entries of one expiry bucket of a keyspace.
    /// </summary>
    /// <param name="keyspacePath">The keyspace's path, as <see cref="ForKeyspace"/> returns it.</param>
    /// <param name="bucket">The bucket, as the second of the unix time that its entries expire in.</param>
    /// <returns>The start of the keyspace's buckets, the bucket in decimal and a "/".</returns>
    /// <exception cref="ArgumentNullException">The keyspace's path is null.</exception>
    public static string ForExpiryBucket(string keyspacePath, long bucket)
    {
        var buckets = ForExpiryBuckets(keyspacePath);

        return string.Create(CultureInfo.InvariantCulture, $"{buckets}{bucket}/");
    }

    /// <summary>
    /// Returns the path of the expiry entry of one key.
    /// </summary>
    /// <param name="keyspacePath">The keyspace's path, as <see cref="ForKeyspace"/> returns it.</param>
    /// <param name="bucket">The bucket, as the second of the unix time that the entry expires in.</param>
    /// <param name="keyPath">The key's path, as <see cref="ForKey"/> returns it.</param>
    /// <returns>The bucket's start, the digest of the key's path and a "/".</returns>
    /// <exception cref="ArgumentNullException">The keyspace's path or the key's path is null.</exception>
    public static string ForExpiryEntry(string keyspacePath, long bucket, string keyPath)
    {
        var start = ForExpiryBucket(keyspacePath, bucket);
        var digest = Digest(keyPath);

        return start + digest + "/";
    }

    /// <summary>
    /// Returns the digest that names a path inside an expiry path.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>The unpadded Base64Url of the SHA-256 of the path's UTF-8.</returns>
    /// <exception cref="ArgumentNullException">The path is null.</exception>
    public static string Digest(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var length = Encoding.UTF8.GetByteCount(path);
        if (length <= DigestStackBytes)
        {
            Span<byte> buffer = stackalloc byte[DigestStackBytes];
            var encoded = Encoding.UTF8.GetBytes(path, buffer);

            return DigestOf(buffer[..encoded]);
        }

        // The path holds no secret, so its bytes go into an array from the shared pool.
        var rented = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            var written = Encoding.UTF8.GetBytes(path, rented);
            var bytes = rented.AsSpan(0, written);

            return DigestOf(bytes);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    /// <summary>
    /// Encodes one segment as a letter for its kind and its value: "t" and the escaped text, or "h" and the digest of
    /// a long text, "n" and the invariant decimal, or "u" and the 32 hex digits of the UUID.
    /// </summary>
    /// <param name="segment">The segment.</param>
    /// <returns>The encoded segment, without a "/".</returns>
    /// <exception cref="ArgumentNullException">The segment is null.</exception>
    /// <exception cref="ArgumentException">The segment holds no value for its kind.</exception>
    public static string EncodeSegment(KeySegment segment)
    {
        ArgumentNullException.ThrowIfNull(segment);

        switch (segment)
        {
            case { Kind: KeySegmentKind.Text, Text: { } text }:
                return EncodeText(text);
            case { Kind: KeySegmentKind.Number, Number: { } number }:
                return string.Create(CultureInfo.InvariantCulture, $"n{number}");
            case { Kind: KeySegmentKind.Uuid, Uuid: { } uuid }:
                return string.Create(CultureInfo.InvariantCulture, $"u{uuid:N}");
            default:
                throw new ArgumentException(
                    "The segment holds no value for its kind.",
                    nameof(segment)
                );
        }
    }

    /// <summary>
    /// Writes the start of every key path of a keyspace: the prefix, the cluster and each encoded segment, each
    /// followed by "/".
    /// </summary>
    /// <param name="destination">The builder that the path is written to.</param>
    /// <param name="keyspace">The keyspace.</param>
    private void WriteKeyspace(StringBuilder destination, Keyspace keyspace)
    {
        destination.Append(Prefix);
        WritePart(destination, keyspace.Cluster);
        WriteSegments(destination, keyspace.Segments);
    }

    /// <summary>
    /// Writes the path of a key: the keyspace's start, the tag, each encoded segment and, for a partition depth above
    /// 0, "p" and the depth, each followed by "/".
    /// </summary>
    /// <param name="destination">The builder that the path is written to.</param>
    /// <param name="key">The key.</param>
    /// <param name="tag">The primitive's tag.</param>
    private void WriteKey(StringBuilder destination, CoordinationKey key, string tag)
    {
        WriteKeyspace(destination, key.Keyspace);
        WritePart(destination, tag);
        WriteSegments(destination, key.Segments);

        // A partition depth is part of a key's identity. "p" starts no encoded segment and no tag, and a depth of 0
        // adds nothing.
        if (key.PartitionDepth > 0)
        {
            destination.Append(CultureInfo.InvariantCulture, $"{DepthMark}{key.PartitionDepth}/");
        }
    }

    /// <summary>
    /// Writes a part of a key path that needs no escaping, such as a cluster or a tag, and the "/" that follows it.
    /// </summary>
    /// <param name="destination">The builder that the part is written to.</param>
    /// <param name="part">The part, which holds only ASCII letters, digits, '-' and '_'.</param>
    private static void WritePart(StringBuilder destination, string part)
    {
        destination.Append(part);
        destination.Append('/');
    }

    /// <summary>
    /// Writes each segment, encoded, and the "/" that follows it.
    /// </summary>
    /// <param name="destination">The builder that the segments are written to.</param>
    /// <param name="segments">The segments.</param>
    private static void WriteSegments(StringBuilder destination, IEnumerable<KeySegment> segments)
    {
        foreach (var segment in segments)
        {
            var encoded = EncodeSegment(segment);
            WritePart(destination, encoded);
        }
    }

    /// <summary>
    /// Encodes the text of a segment: "t" and the text's ASCII letters, digits, '-', '.' and '_' as they are and every
    /// other UTF-8 byte as '~' and two uppercase hex digits; or, once that passes 64 characters, "h" and the digest.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The encoded text.</returns>
    private static string EncodeText(string text)
    {
        Span<byte> buffer = stackalloc byte[MaxTextBytes];
        var length = Encoding.UTF8.GetBytes(text, buffer);
        var bytes = buffer[..length];

        var escapedLength = 0;
        foreach (var value in bytes)
        {
            escapedLength += IsUnreserved((char)value) ? 1 : 3;
        }

        if (escapedLength > MaxEscapedLength)
        {
            return "h" + DigestOf(bytes);
        }

        var escaped = new StringBuilder(escapedLength + 1);
        escaped.Append('t');
        foreach (var value in bytes)
        {
            if (IsUnreserved((char)value))
            {
                escaped.Append((char)value);
            }
            else
            {
                escaped.Append('~');
                escaped.Append(HexDigits[value >> 4]);
                escaped.Append(HexDigits[value & 0xF]);
            }
        }

        return escaped.ToString();
    }

    /// <summary>
    /// Returns the unpadded Base64Url of the SHA-256 of some bytes.
    /// </summary>
    /// <param name="bytes">The bytes.</param>
    /// <returns>The 43 characters of the hash.</returns>
    private static string DigestOf(ReadOnlySpan<byte> bytes)
    {
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(bytes, hash);

        return Base64Url.EncodeToString(hash);
    }

    /// <summary>
    /// Determines whether the escaped text of a segment keeps a character as it is.
    /// </summary>
    /// <param name="character">The character, from one UTF-8 byte.</param>
    /// <returns>True for an ASCII letter or digit, '-', '.' and '_'.</returns>
    private static bool IsUnreserved(char character) =>
        character is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9')
        || character is '-' or '.' or '_';

    /// <summary>
    /// Checks that a tag is "_" and 1 or more lowercase letters.
    /// </summary>
    /// <param name="tag">The tag.</param>
    /// <exception cref="ArgumentNullException">The tag is null.</exception>
    /// <exception cref="ArgumentException">The tag is not valid.</exception>
    private static void ValidateTag(string tag)
    {
        ArgumentNullException.ThrowIfNull(tag);

        if (!TagPattern.IsMatch(tag))
        {
            throw new ArgumentException(
                $"'{tag}' is not a tag: use \"_\" and 1 or more lowercase letters.",
                nameof(tag)
            );
        }
    }

    /// <summary>
    /// Checks that a name in a key path, such as a session's ID, is 1 or more lowercase letters, digits and '-'.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="paramName">The name of the parameter that holds the name.</param>
    /// <exception cref="ArgumentNullException">The name is null.</exception>
    /// <exception cref="ArgumentException">The name is empty or holds another character.</exception>
    private static void CheckName(string name, string paramName)
    {
        ArgumentNullException.ThrowIfNull(name, paramName);

        var valid = name.Length > 0;
        foreach (var character in name)
        {
            valid &= character is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-';
        }

        if (!valid)
        {
            throw new ArgumentException(NameMessage, paramName);
        }
    }
}
