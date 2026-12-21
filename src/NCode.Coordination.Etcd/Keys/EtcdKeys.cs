// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Buffers;
using System.Buffers.Text;
using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using NCode.Coordination.Etcd.Server;

namespace NCode.Coordination.Etcd.Keys;

/// <summary>
/// Encodes keyspaces and keys as etcd key names under one configured prefix, so the keys of one keyspace, of one
/// primitive and of one key prefix each form a contiguous range.
/// </summary>
/// <remarks>
/// A key name is the prefix, the cluster and each keyspace segment, a primitive's tag and each key segment, every part
/// followed by "/". A segment is escaped so it holds no "/", which keeps one key's names from falling in another's
/// range.
/// </remarks>
// ADR-1049 rules 1 and 2.
internal sealed partial class EtcdKeys
{
    /// <summary>
    /// The key prefix when the options set none.
    /// </summary>
    public const string DefaultPrefix = "ncode-coordination/";

    // ADR-1049 rule 1 gives each primitive its tag. A tag that no code uses yet is reserved for its primitive's story,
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
    /// The longest key prefix, in characters.
    /// </summary>
    public const int MaxPrefixLength = 128;

    /// <summary>
    /// The length of a session id: the ID of its lease as lowercase hex digits.
    /// </summary>
    public const int SessionIdLength = 16;

    /// <summary>
    /// The message of the failure of a key name whose last part starts with "p" and is not a partition depth.
    /// </summary>
    public const string DepthMessage =
        "The etcd key ends with a part that starts with 'p' and is not 'p' and a partition depth above 0.";

    /// <summary>
    /// The longest escaped text, in characters, that a segment keeps as text before it is replaced by its digest.
    /// </summary>
    private const int MaxEscapedLength = 64;

    /// <summary>
    /// The most UTF-8 bytes of a text segment: 3 for each of its UTF-16 characters.
    /// </summary>
    private const int MaxTextBytes = KeySegment.MaxTextLength * 3;

    /// <summary>
    /// The most bytes of an encoded number: "n" and the 20 characters of the least 64-bit integer.
    /// </summary>
    private const int MaxNumberBytes = 21;

    /// <summary>
    /// The bytes of an encoded UUID: "u" and 32 hex digits.
    /// </summary>
    private const int UuidBytes = 33;

    /// <summary>
    /// The bytes of an encoded digest: "h" and the 43 characters of a SHA-256 hash in unpadded Base64Url.
    /// </summary>
    private const int DigestBytes = 44;

    /// <summary>
    /// The letter that starts the part of a key name that holds the key's partition depth.
    /// </summary>
    private const char DepthMark = 'p';

    /// <summary>
    /// Gets the byte that follows each part of a key name.
    /// </summary>
    private static ReadOnlySpan<byte> Separator => "/"u8;

    /// <summary>
    /// Gets the byte that follows a key's name where the keys a primitive keeps under that key start.
    /// </summary>
    private static ReadOnlySpan<byte> OwnMark => "_"u8;

    /// <summary>
    /// Gets the hex digits that an escaped byte is written with, indexed by the value of each half of the byte.
    /// </summary>
    private static ReadOnlySpan<byte> HexDigits => "0123456789ABCDEF"u8;

    /// <summary>
    /// Gets the part, and its "/", that follows the prefix in the key names that a startup probe writes.
    /// </summary>
    private static ReadOnlySpan<byte> ProbePart => "_probe/"u8;

    /// <summary>
    /// Gets the message of the exception for a key prefix that is not valid.
    /// </summary>
    public static string PrefixMessage { get; } =
        string.Create(
            CultureInfo.InvariantCulture,
            $"A key prefix is 1 to {MaxPrefixLength} letters, digits, '-', '_', '.' and '/', ending in '/'."
        );

    /// <summary>
    /// Gets the pattern of the characters of a valid key prefix: letters, digits, '-', '_', '.' and '/', ending in
    /// "/". <see cref="IsValidPrefix"/> checks the length.
    /// </summary>
    [GeneratedRegex(@"^[A-Za-z0-9._/-]*/\z")]
    private static partial Regex PrefixPattern { get; }

    /// <summary>
    /// Gets the pattern of a valid primitive tag: "_" and 1 or more lowercase letters.
    /// </summary>
    [GeneratedRegex(@"^_[a-z]+\z")]
    private static partial Regex TagPattern { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="EtcdKeys"/> class.
    /// </summary>
    /// <param name="prefix">The key prefix: 1 to 128 letters, digits, '-', '_', '.' and '/', ending in '/'.</param>
    /// <exception cref="ArgumentNullException">The prefix is null.</exception>
    /// <exception cref="ArgumentException">The prefix is not valid.</exception>
    public EtcdKeys(string prefix)
    {
        ArgumentNullException.ThrowIfNull(prefix);

        if (!IsValidPrefix(prefix))
        {
            throw new ArgumentException(PrefixMessage, nameof(prefix));
        }

        Prefix = prefix;
    }

    /// <summary>
    /// Gets the key prefix every key name starts with.
    /// </summary>
    public string Prefix { get; }

    /// <summary>
    /// Determines whether a text is a valid key prefix.
    /// </summary>
    /// <param name="prefix">The text.</param>
    /// <returns>True for 1 to 128 letters, digits, '-', '_', '.' and '/' that end in '/'.</returns>
    public static bool IsValidPrefix(string? prefix) =>
        prefix is not null && prefix.Length <= MaxPrefixLength && PrefixPattern.IsMatch(prefix);

    /// <summary>
    /// Returns the start of every key name of a keyspace.
    /// </summary>
    /// <param name="keyspace">The keyspace.</param>
    /// <returns>The prefix, the cluster and each encoded segment, each followed by "/", as UTF-8.</returns>
    /// <exception cref="ArgumentNullException">The keyspace is null.</exception>
    public byte[] ForKeyspace(Keyspace keyspace)
    {
        ArgumentNullException.ThrowIfNull(keyspace);

        using var name = new EtcdPooledBuffer();
        WriteKeyspace(name, keyspace);

        return name.WrittenMemory.ToArray();
    }

    /// <summary>
    /// Returns the start of every key name of one primitive in a keyspace.
    /// </summary>
    /// <param name="keyspace">The keyspace.</param>
    /// <param name="tag">The primitive's tag: "_" and 1 or more lowercase letters.</param>
    /// <returns>The keyspace's start, the tag and a "/", as UTF-8.</returns>
    /// <exception cref="ArgumentNullException">The keyspace or the tag is null.</exception>
    /// <exception cref="ArgumentException">The tag is not valid.</exception>
    public byte[] ForPrimitive(Keyspace keyspace, string tag)
    {
        ArgumentNullException.ThrowIfNull(keyspace);
        ValidateTag(tag);

        using var name = new EtcdPooledBuffer();
        WriteKeyspace(name, keyspace);
        WritePart(name, tag);

        return name.WrittenMemory.ToArray();
    }

    /// <summary>
    /// Returns the key name of one key, or the start of the names under it.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="tag">The primitive's tag: "_" and 1 or more lowercase letters.</param>
    /// <returns>
    /// The primitive's start and each encoded key segment, each followed by "/", and, for a partition depth above 0,
    /// "p" and the depth, followed by "/", as UTF-8.
    /// </returns>
    /// <exception cref="ArgumentNullException">The key or the tag is null.</exception>
    /// <exception cref="ArgumentException">The tag is not valid.</exception>
    public byte[] ForKey(CoordinationKey key, string tag)
    {
        ArgumentNullException.ThrowIfNull(key);
        ValidateTag(tag);

        using var name = new EtcdPooledBuffer();
        WriteKey(name, key, tag);

        return name.WrittenMemory.ToArray();
    }

    /// <summary>
    /// Returns the start of the names of the keys that a primitive keeps under a key, such as a set's members.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="tag">The primitive's tag: "_" and 1 or more lowercase letters.</param>
    /// <returns>The key's name and "_", as UTF-8.</returns>
    /// <exception cref="ArgumentNullException">The key or the tag is null.</exception>
    /// <exception cref="ArgumentException">The tag is not valid.</exception>
    public byte[] ForOwnKeys(CoordinationKey key, string tag)
    {
        ArgumentNullException.ThrowIfNull(key);
        ValidateTag(tag);

        using var name = new EtcdPooledBuffer();
        WriteKey(name, key, tag);
        name.Write(OwnMark);

        return name.WrittenMemory.ToArray();
    }

    /// <summary>
    /// Returns the name of one of the keys that a primitive keeps under a key, such as a set's member.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="tag">The primitive's tag: "_" and 1 or more lowercase letters.</param>
    /// <param name="segment">The segment that names the own key.</param>
    /// <returns>The key's name, "_", the encoded segment and a "/", as UTF-8.</returns>
    /// <exception cref="ArgumentNullException">The key, the tag or the segment is null.</exception>
    /// <exception cref="ArgumentException">
    /// The tag is not valid, or the segment holds no value for its kind.
    /// </exception>
    public byte[] ForOwnKey(CoordinationKey key, string tag, KeySegment segment)
    {
        ArgumentNullException.ThrowIfNull(key);
        ValidateTag(tag);
        ArgumentNullException.ThrowIfNull(segment);

        using var name = new EtcdPooledBuffer();
        WriteKey(name, key, tag);
        name.Write(OwnMark);
        WriteSegment(name, segment);
        name.Write(Separator);

        return name.WrittenMemory.ToArray();
    }

    /// <summary>
    /// Returns the start of the key names that one startup probe writes.
    /// </summary>
    /// <param name="token">The probe's token: 1 or more lowercase hex digits.</param>
    /// <returns>The prefix, "_probe/", the token and a "/", as UTF-8.</returns>
    /// <exception cref="ArgumentNullException">The token is null.</exception>
    /// <exception cref="ArgumentException">
    /// The token is empty or has a character that is not a lowercase hex digit.
    /// </exception>
    public byte[] ForProbe(string token)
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

        using var name = new EtcdPooledBuffer();
        Encoding.UTF8.GetBytes(Prefix, name);
        name.Write(ProbePart);
        WritePart(name, token);

        return name.WrittenMemory.ToArray();
    }

    /// <summary>
    /// Returns the name of the marker key of a session, which the session's etcd lease holds while the session lives.
    /// </summary>
    /// <param name="keyspace">The keyspace of the session.</param>
    /// <param name="id">The session's id: the ID of its lease as 16 lowercase hex digits.</param>
    /// <returns>The keyspace's start, the sessions' tag and the id, each followed by "/", as UTF-8.</returns>
    /// <exception cref="ArgumentNullException">The keyspace or the id is null.</exception>
    /// <exception cref="ArgumentException">The id is not 16 lowercase hex digits.</exception>
    // ADR-1050 rule 1.
    public byte[] ForSession(Keyspace keyspace, string id)
    {
        ArgumentNullException.ThrowIfNull(keyspace);
        ArgumentNullException.ThrowIfNull(id);

        if (!IsSessionId(id))
        {
            throw new ArgumentException(
                $"'{id}' is not a session id: use {SessionIdLength} lowercase hex digits.",
                nameof(id)
            );
        }

        using var name = new EtcdPooledBuffer();
        WriteKeyspace(name, keyspace);
        WritePart(name, Sessions);
        WritePart(name, id);

        return name.WrittenMemory.ToArray();
    }

    /// <summary>
    /// Determines whether a text is a session id: the ID of a lease as 16 lowercase hex digits.
    /// </summary>
    /// <param name="id">The text.</param>
    /// <returns>True for exactly 16 characters, each a digit or a lowercase letter from 'a' to 'f'.</returns>
    public static bool IsSessionId(string? id)
    {
        if (id is null || id.Length != SessionIdLength)
        {
            return false;
        }

        foreach (var character in id)
        {
            if (character is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Returns the exclusive end of the range of every key name that starts with a prefix.
    /// </summary>
    /// <param name="prefix">The prefix.</param>
    /// <returns>
    /// The bytes up to the last one below 0xFF, with that one raised by 1; or a single 0 when every byte is 0xFF,
    /// which etcd reads as the end of the key space.
    /// </returns>
    public static byte[] RangeEnd(ReadOnlySpan<byte> prefix)
    {
        for (var index = prefix.Length - 1; index >= 0; index--)
        {
            if (prefix[index] == byte.MaxValue)
            {
                continue;
            }

            var end = prefix[..(index + 1)].ToArray();
            end[index]++;

            return end;
        }

        return [0];
    }

    /// <summary>
    /// Reads the partition depth of the key that a key name names.
    /// </summary>
    /// <param name="name">The key name, as <see cref="ForKey"/> returns it.</param>
    /// <returns>
    /// The depth that the name's last part gives as "p" and the depth, or 0 when its last part doesn't start with "p".
    /// </returns>
    /// <exception cref="FormatException">
    /// The name's last part starts with "p" and is not "p" and a depth above 0 without a leading zero.
    /// </exception>
    public static int PartitionDepthOf(ReadOnlySpan<byte> name)
    {
        var parts = name.EndsWith(Separator) ? name[..^1] : name;
        var start = parts.LastIndexOf(Separator) + 1;
        var last = parts[start..];
        if (last.IsEmpty || last[0] != DepthMark)
        {
            return 0;
        }

        var digits = last[1..];
        var parsed = Utf8Parser.TryParse(digits, out int depth, out var consumed);
        if (!parsed || consumed != digits.Length || digits[0] is < (byte)'1' or > (byte)'9')
        {
            throw new FormatException(DepthMessage);
        }

        return depth;
    }

    /// <summary>
    /// Writes the start of every key name of a keyspace: the prefix, the cluster and each encoded segment, each
    /// followed by "/".
    /// </summary>
    /// <param name="destination">The buffer that the name is written to.</param>
    /// <param name="keyspace">The keyspace.</param>
    private void WriteKeyspace(IBufferWriter<byte> destination, Keyspace keyspace)
    {
        Encoding.UTF8.GetBytes(Prefix, destination);
        WritePart(destination, keyspace.Cluster);
        WriteSegments(destination, keyspace.Segments);
    }

    /// <summary>
    /// Writes the name of a key: the keyspace's start, the tag, each encoded segment and, for a partition depth above
    /// 0, "p" and the depth, each followed by "/".
    /// </summary>
    /// <param name="destination">The buffer that the name is written to.</param>
    /// <param name="key">The key.</param>
    /// <param name="tag">The primitive's tag.</param>
    private void WriteKey(IBufferWriter<byte> destination, CoordinationKey key, string tag)
    {
        WriteKeyspace(destination, key.Keyspace);
        WritePart(destination, tag);
        WriteSegments(destination, key.Segments);

        // "p" starts no encoded segment and no tag, and a depth of 0 adds nothing.
        if (key.PartitionDepth > 0)
        {
            var depth = key.PartitionDepth.ToString(CultureInfo.InvariantCulture);
            WritePart(destination, DepthMark + depth);
        }
    }

    /// <summary>
    /// Writes a part of a key name that needs no escaping, such as a cluster or a tag, and the "/" that follows it.
    /// </summary>
    /// <param name="destination">The buffer that the part is written to.</param>
    /// <param name="part">The part, which holds only ASCII letters, digits, '-' and '_'.</param>
    private static void WritePart(IBufferWriter<byte> destination, string part)
    {
        Encoding.UTF8.GetBytes(part, destination);
        destination.Write(Separator);
    }

    /// <summary>
    /// Writes each segment, encoded, and the "/" that follows it.
    /// </summary>
    /// <param name="destination">The buffer that the segments are written to.</param>
    /// <param name="segments">The segments.</param>
    private static void WriteSegments(
        IBufferWriter<byte> destination,
        ImmutableArray<KeySegment> segments
    )
    {
        foreach (var segment in segments)
        {
            WriteSegment(destination, segment);
            destination.Write(Separator);
        }
    }

    /// <summary>
    /// Writes one segment as a letter for its kind and its value: "t" and the escaped text, or "h" and the digest of a
    /// long text, "n" and the invariant decimal, or "u" and the 32 hex digits of the UUID.
    /// </summary>
    /// <param name="destination">The buffer that the segment is written to.</param>
    /// <param name="segment">The segment.</param>
    /// <exception cref="ArgumentException">The segment holds no value for its kind.</exception>
    private static void WriteSegment(IBufferWriter<byte> destination, KeySegment segment)
    {
        switch (segment)
        {
            case { Kind: KeySegmentKind.Text, Text: { } text }:
                WriteText(destination, text);
                break;
            case { Kind: KeySegmentKind.Number, Number: { } number }:
                WriteNumber(destination, number);
                break;
            case { Kind: KeySegmentKind.Uuid, Uuid: { } uuid }:
                WriteUuid(destination, uuid);
                break;
            default:
                throw new ArgumentException(
                    "The segment holds no value for its kind.",
                    nameof(segment)
                );
        }
    }

    /// <summary>
    /// Writes the text of a segment: "t" and the text's ASCII letters, digits, '-', '.' and '_' as they are and every
    /// other UTF-8 byte as '~' and two uppercase hex digits; or, once that passes 64 characters, "h" and the digest.
    /// </summary>
    /// <param name="destination">The buffer that the segment is written to.</param>
    /// <param name="text">The text.</param>
    private static void WriteText(IBufferWriter<byte> destination, string text)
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
            WriteDigest(destination, bytes);
            return;
        }

        var span = destination.GetSpan(escapedLength + 1);
        span[0] = (byte)'t';
        var position = 1;
        foreach (var value in bytes)
        {
            if (IsUnreserved((char)value))
            {
                span[position] = value;
                position += 1;
            }
            else
            {
                span[position] = (byte)'~';
                span[position + 1] = HexDigits[value >> 4];
                span[position + 2] = HexDigits[value & 0xF];
                position += 3;
            }
        }

        destination.Advance(position);
    }

    /// <summary>
    /// Writes "h" and the unpadded Base64Url of the SHA-256 of a text's UTF-8.
    /// </summary>
    /// <param name="destination">The buffer that the segment is written to.</param>
    /// <param name="bytes">The UTF-8 of the text.</param>
    private static void WriteDigest(IBufferWriter<byte> destination, ReadOnlySpan<byte> bytes)
    {
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(bytes, hash);

        var span = destination.GetSpan(DigestBytes);
        span[0] = (byte)'h';
        var digits = span[1..];
        var written = Base64Url.EncodeToUtf8(hash, digits);

        destination.Advance(1 + written);
    }

    /// <summary>
    /// Writes "n" and the invariant decimal of a number.
    /// </summary>
    /// <param name="destination">The buffer that the segment is written to.</param>
    /// <param name="number">The number.</param>
    /// <exception cref="InvalidOperationException">The buffer gave fewer bytes than it was asked for.</exception>
    private static void WriteNumber(IBufferWriter<byte> destination, long number)
    {
        var span = destination.GetSpan(MaxNumberBytes);
        span[0] = (byte)'n';
        var digits = span[1..];
        var formatted = number.TryFormat(
            digits,
            out var written,
            provider: CultureInfo.InvariantCulture
        );
        if (!formatted)
        {
            throw new InvalidOperationException(
                "The buffer has too few bytes for the digits of a 64-bit integer."
            );
        }

        destination.Advance(1 + written);
    }

    /// <summary>
    /// Writes "u" and the 32 lowercase hex digits of a UUID.
    /// </summary>
    /// <param name="destination">The buffer that the segment is written to.</param>
    /// <param name="uuid">The UUID.</param>
    /// <exception cref="InvalidOperationException">The buffer gave fewer bytes than it was asked for.</exception>
    private static void WriteUuid(IBufferWriter<byte> destination, Guid uuid)
    {
        var span = destination.GetSpan(UuidBytes);
        span[0] = (byte)'u';
        var digits = span[1..];
        var formatted = uuid.TryFormat(digits, out var written, "N");
        if (!formatted)
        {
            throw new InvalidOperationException(
                "The buffer has too few bytes for the 32 hex digits of a UUID."
            );
        }

        destination.Advance(1 + written);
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
}
