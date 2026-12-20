// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;

namespace NCode.Coordination.Etcd.Values;

/// <summary>
/// Writes and reads the values that the provider keeps under a primitive's keys.
/// </summary>
// ADR-1049 rule 3.
internal static class EtcdStates
{
    /// <summary>
    /// The version of the value's format that the provider writes and reads.
    /// </summary>
    public const int CurrentVersion = 1;

    /// <summary>
    /// The message of the failure when a value isn't one the provider wrote.
    /// </summary>
    public const string UnreadableMessage =
        "A value under the provider's key prefix in etcd isn't one the provider wrote, so the operation stopped.";

    /// <summary>
    /// Writes the value that a key of a primitive holds.
    /// </summary>
    /// <param name="key">The key the value belongs to.</param>
    /// <param name="count">The count that the key holds.</param>
    /// <param name="member">The member of a set that the key holds, or null for any other primitive.</param>
    /// <returns>The value's UTF-8 JSON.</returns>
    /// <exception cref="ArgumentNullException">The key is null.</exception>
    public static byte[] Write(CoordinationKey key, long count = 0, KeySegment? member = null)
    {
        ArgumentNullException.ThrowIfNull(key);

        var segments = new EtcdSegmentValue[key.Segments.Length];
        for (var position = 0; position < segments.Length; position++)
        {
            segments[position] = ToValue(key.Segments[position]);
        }

        var state = new EtcdState
        {
            Version = CurrentVersion,
            Key = segments,
            Depth = key.PartitionDepth,
            Count = count,
            Member = member is null ? null : ToValue(member),
        };

        return JsonSerializer.SerializeToUtf8Bytes(state, EtcdStateContext.Default.EtcdState);
    }

    /// <summary>
    /// Reads the value that a key of a primitive holds.
    /// </summary>
    /// <param name="value">The value's bytes, or null when the key holds none.</param>
    /// <returns>The state that the value holds.</returns>
    /// <exception cref="CoordinationException">
    /// The value is null or isn't one the provider wrote, with code <c>unavailable</c> and the outcome known.
    /// </exception>
    public static EtcdState Read(byte[]? value)
    {
        if (value is null)
        {
            throw Unreadable(null);
        }

        EtcdState? state;
        try
        {
            state = JsonSerializer.Deserialize(value, EtcdStateContext.Default.EtcdState);
        }
        catch (JsonException exception)
        {
            throw Unreadable(exception);
        }

        if (state is null || state.Version != CurrentVersion)
        {
            throw Unreadable(null);
        }

        return state;
    }

    /// <summary>
    /// Reads the member of a set that a key of the set holds.
    /// </summary>
    /// <param name="value">The value's bytes, or null when the key holds none.</param>
    /// <returns>The member.</returns>
    /// <exception cref="CoordinationException">
    /// The value isn't one the provider wrote, or holds no member or one that isn't valid, with code
    /// <c>unavailable</c> and the outcome known.
    /// </exception>
    public static KeySegment ReadMember(byte[]? value)
    {
        var member = Read(value).Member;
        if (member is null)
        {
            throw Unreadable(null);
        }

        try
        {
            return (member.Text, member.Number, member.Uuid) switch
            {
                ({ } text, null, null) => KeySegment.FromString(text),
                (null, { } number, null) => KeySegment.FromInt64(number),
                (null, null, { } uuid) => KeySegment.FromGuid(uuid),
                _ => throw Unreadable(null),
            };
        }
        catch (ArgumentException exception)
        {
            throw Unreadable(exception);
        }
    }

    /// <summary>
    /// Maps a key segment to the form that a value holds it in.
    /// </summary>
    /// <param name="segment">The segment.</param>
    /// <returns>The segment's value, with only the field of its kind set.</returns>
    private static EtcdSegmentValue ToValue(KeySegment segment)
    {
        return segment.Kind switch
        {
            KeySegmentKind.Text => new EtcdSegmentValue { Text = segment.Text },
            KeySegmentKind.Number => new EtcdSegmentValue { Number = segment.Number },
            _ => new EtcdSegmentValue { Uuid = segment.Uuid },
        };
    }

    /// <summary>
    /// Creates the failure of a value that isn't one the provider wrote.
    /// </summary>
    /// <param name="inner">The exception that showed it, or null.</param>
    /// <returns>The failure, which is <c>unavailable</c> and not applied.</returns>
    private static CoordinationException Unreadable(Exception? inner)
    {
        return new CoordinationException(
            CoordinationErrorCodes.Unavailable,
            outcomeUnknown: false,
            UnreadableMessage,
            inner
        );
    }
}
