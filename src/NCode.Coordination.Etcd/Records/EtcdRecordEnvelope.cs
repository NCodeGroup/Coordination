// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Binary;
using System.Text;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Records;

/// <summary>
/// Writes a record's value as the binary envelope that etcd stores, and reads the envelope back.
/// </summary>
/// <remarks>
/// The envelope is the version byte, the count of the key's segments, each segment as its kind letter and its value,
/// then the record's bytes. It holds nothing else, so the same key and bytes always give the same envelope, which a
/// value-equals condition compares with the stored value. A text segment is its UTF-8 length as a big-endian 16-bit
/// number and its UTF-8 bytes, a number segment is a big-endian 64-bit number, and a UUID segment is its 16 bytes in
/// big-endian order.
/// </remarks>
// ADR-1049 rule 3 and ADR-1048 rule 8.
internal static class EtcdRecordEnvelope
{
    /// <summary>
    /// The version of the envelope, which is its first byte.
    /// </summary>
    public const byte Version = 1;

    /// <summary>
    /// The message of the failure of a value that is not an envelope of this version.
    /// </summary>
    public const string UnreadableMessage =
        "The etcd key holds a value that is not a record envelope of version 1.";

    /// <summary>
    /// The kind letter of a text segment.
    /// </summary>
    private const byte TextKind = (byte)'t';

    /// <summary>
    /// The kind letter of a number segment.
    /// </summary>
    private const byte NumberKind = (byte)'n';

    /// <summary>
    /// The kind letter of a UUID segment.
    /// </summary>
    private const byte UuidKind = (byte)'u';

    /// <summary>
    /// The size of the version byte and the count of segments.
    /// </summary>
    public const int HeaderSize = 2;

    /// <summary>
    /// The size of a segment's kind letter.
    /// </summary>
    public const int KindSize = 1;

    /// <summary>
    /// The size of the length of a text segment's bytes.
    /// </summary>
    public const int TextLengthSize = sizeof(ushort);

    /// <summary>
    /// The size of a number segment's value.
    /// </summary>
    private const int NumberSize = sizeof(long);

    /// <summary>
    /// The size of a UUID segment's value.
    /// </summary>
    private const int UuidSize = 16;

    /// <summary>
    /// Gets the UTF-8 encoding that refuses bytes that are not well-formed.
    /// </summary>
    private static UTF8Encoding StrictUtf8 { get; } =
        new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Writes the envelope of a record.
    /// </summary>
    /// <param name="key">The key of the record. Its partition depth is not written.</param>
    /// <param name="value">The record's bytes.</param>
    /// <returns>The envelope.</returns>
    /// <exception cref="ArgumentNullException">The key is null.</exception>
    public static byte[] Write(CoordinationKey key, ReadOnlyMemory<byte> value)
    {
        ArgumentNullException.ThrowIfNull(key);

        var length = HeaderSize + value.Length;
        foreach (var segment in key.Segments)
        {
            length += KindSize;
            length += segment.Kind switch
            {
                KeySegmentKind.Text => TextLengthSize
                    + StrictUtf8.GetByteCount(segment.Text ?? string.Empty),
                KeySegmentKind.Number => NumberSize,
                _ => UuidSize,
            };
        }

        var bytes = new byte[length];
        bytes[0] = Version;
        bytes[1] = (byte)key.Segments.Length;

        var offset = HeaderSize;
        foreach (var segment in key.Segments)
        {
            switch (segment.Kind)
            {
                case KeySegmentKind.Text:
                    var text = segment.Text ?? string.Empty;
                    var textLength = StrictUtf8.GetByteCount(text);
                    bytes[offset] = TextKind;
                    offset += KindSize;
                    var textLengthTarget = bytes.AsSpan(offset, TextLengthSize);
                    BinaryPrimitives.WriteUInt16BigEndian(textLengthTarget, (ushort)textLength);
                    offset += TextLengthSize;
                    var textTarget = bytes.AsSpan(offset, textLength);
                    offset += StrictUtf8.GetBytes(text, textTarget);
                    break;

                case KeySegmentKind.Number:
                    bytes[offset] = NumberKind;
                    offset += KindSize;
                    var numberTarget = bytes.AsSpan(offset, NumberSize);
                    var numberValue = segment.Number.GetValueOrDefault();
                    BinaryPrimitives.WriteInt64BigEndian(numberTarget, numberValue);
                    offset += NumberSize;
                    break;

                default:
                    bytes[offset] = UuidKind;
                    offset += KindSize;
                    var uuidTarget = bytes.AsSpan(offset, UuidSize);
                    var uuidValue = segment.Uuid.GetValueOrDefault();
                    // The target is exactly the 16 bytes that a UUID fills, so the write can't fail and its result
                    // tells nothing.
                    _ = uuidValue.TryWriteBytes(uuidTarget, bigEndian: true, out _);
                    offset += UuidSize;
                    break;
            }
        }

        var valueTarget = bytes.AsSpan(offset);
        value.Span.CopyTo(valueTarget);
        return bytes;
    }

    /// <summary>
    /// Reads a record from the key and the value that etcd holds, giving it the segments its envelope holds and the
    /// partition depth its etcd key names.
    /// </summary>
    /// <param name="keyspace">The keyspace the record belongs to.</param>
    /// <param name="keyValue">The key and the value that etcd holds.</param>
    /// <returns>The record, whose revision is the key's last modification.</returns>
    /// <exception cref="ArgumentNullException">The keyspace or the key and value is null.</exception>
    /// <exception cref="FormatException">
    /// The value is not a record envelope of version 1, or the etcd key names a partition depth that is not one or
    /// that the envelope's segments are too few for.
    /// </exception>
    public static StoredRecord Read(Keyspace keyspace, EtcdKeyValue keyValue)
    {
        ArgumentNullException.ThrowIfNull(keyspace);
        ArgumentNullException.ThrowIfNull(keyValue);

        var segments = ReadSegments(keyValue.Value ?? [], out var value);
        var depth = EtcdKeys.PartitionDepthOf(keyValue.Key);

        try
        {
            var key = new CoordinationKey(keyspace, segments) { PartitionDepth = depth };
            var revision = new Revision(keyValue.ModRevision);
            return new StoredRecord(key, value, revision);
        }
        catch (ArgumentException exception)
        {
            throw new FormatException(UnreadableMessage, exception);
        }
    }

    /// <summary>
    /// Reads a record from the key and the value that etcd holds, giving it the caller's key.
    /// </summary>
    /// <param name="key">The caller's key, which the record keeps with its partition depth.</param>
    /// <param name="keyValue">The key and the value that etcd holds.</param>
    /// <returns>The record, whose revision is the key's last modification.</returns>
    /// <exception cref="ArgumentNullException">The key or the key and value is null.</exception>
    /// <exception cref="FormatException">The value is not a record envelope of version 1.</exception>
    public static StoredRecord Read(CoordinationKey key, EtcdKeyValue keyValue)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(keyValue);

        // The caller's key stands in for the stored segments, so only the envelope's check and its value are kept.
        _ = ReadSegments(keyValue.Value ?? [], out var value);

        try
        {
            var revision = new Revision(keyValue.ModRevision);
            return new StoredRecord(key, value, revision);
        }
        catch (ArgumentException exception)
        {
            throw new FormatException(UnreadableMessage, exception);
        }
    }

    /// <summary>
    /// Reads the segments of an envelope and finds where the record's bytes begin.
    /// </summary>
    /// <param name="bytes">The envelope.</param>
    /// <param name="value">The record's bytes, which follow the segments.</param>
    /// <returns>The segments.</returns>
    /// <exception cref="FormatException">The bytes are not a record envelope of version 1.</exception>
    private static KeySegment[] ReadSegments(byte[] bytes, out ReadOnlyMemory<byte> value)
    {
        if (bytes.Length < HeaderSize || bytes[0] != Version)
        {
            throw new FormatException(UnreadableMessage);
        }

        var count = (int)bytes[1];
        if (count is 0 or > CoordinationKey.MaxSegments)
        {
            throw new FormatException(UnreadableMessage);
        }

        var segments = new KeySegment[count];
        var offset = HeaderSize;
        for (var i = 0; i < count; i++)
        {
            if (offset + KindSize > bytes.Length)
            {
                throw new FormatException(UnreadableMessage);
            }

            var kind = bytes[offset];
            offset += KindSize;

            switch (kind)
            {
                case TextKind:
                    if (offset + TextLengthSize > bytes.Length)
                    {
                        throw new FormatException(UnreadableMessage);
                    }

                    var textLengthSource = bytes.AsSpan(offset, TextLengthSize);
                    var textLength = BinaryPrimitives.ReadUInt16BigEndian(textLengthSource);
                    offset += TextLengthSize;
                    if (offset + textLength > bytes.Length)
                    {
                        throw new FormatException(UnreadableMessage);
                    }

                    try
                    {
                        var text = StrictUtf8.GetString(bytes, offset, textLength);
                        segments[i] = KeySegment.FromString(text);
                    }
                    catch (ArgumentException exception)
                    {
                        throw new FormatException(UnreadableMessage, exception);
                    }

                    offset += textLength;
                    break;

                case NumberKind:
                    if (offset + NumberSize > bytes.Length)
                    {
                        throw new FormatException(UnreadableMessage);
                    }

                    var numberSource = bytes.AsSpan(offset, NumberSize);
                    var number = BinaryPrimitives.ReadInt64BigEndian(numberSource);
                    segments[i] = KeySegment.FromInt64(number);
                    offset += NumberSize;
                    break;

                case UuidKind:
                    if (offset + UuidSize > bytes.Length)
                    {
                        throw new FormatException(UnreadableMessage);
                    }

                    var uuidSource = bytes.AsSpan(offset, UuidSize);
                    var uuid = new Guid(uuidSource, bigEndian: true);
                    segments[i] = KeySegment.FromGuid(uuid);
                    offset += UuidSize;
                    break;

                default:
                    throw new FormatException(UnreadableMessage);
            }
        }

        value = bytes.AsMemory(offset);
        return segments;
    }
}
