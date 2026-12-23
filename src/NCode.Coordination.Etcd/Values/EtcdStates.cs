// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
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
        var segments = SegmentsOf(key);
        var state = new EtcdState
        {
            Version = CurrentVersion,
            Key = segments,
            Count = count,
            Member = member is null ? null : ToValue(member),
        };

        return Serialize(state);
    }

    /// <summary>
    /// Writes the typed segments of a key as a value holds them.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <returns>Each segment of the key, in order, with only the field of its kind set.</returns>
    /// <exception cref="ArgumentNullException">The key is null.</exception>
    public static EtcdSegmentValue[] SegmentsOf(CoordinationKey key)
    {
        ArgumentNullException.ThrowIfNull(key);

        var segments = new EtcdSegmentValue[key.Segments.Length];
        for (var position = 0; position < segments.Length; position++)
        {
            segments[position] = ToValue(key.Segments[position]);
        }

        return segments;
    }

    /// <summary>
    /// Writes a state as the value that a key of a primitive holds.
    /// </summary>
    /// <param name="state">The state, whose version is <see cref="CurrentVersion"/>.</param>
    /// <returns>The value's UTF-8 JSON.</returns>
    /// <exception cref="ArgumentNullException">The state is null.</exception>
    public static byte[] Serialize(EtcdState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        return JsonSerializer.SerializeToUtf8Bytes(state, EtcdStateContext.Default.EtcdState);
    }

    /// <summary>
    /// Writes the value of a key that marks something by being present, such as a session's marker, and so holds no
    /// key and no state.
    /// </summary>
    /// <returns>The value's UTF-8 JSON.</returns>
    public static byte[] WriteMarker()
    {
        var state = new EtcdState { Version = CurrentVersion };

        return Serialize(state);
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
    /// Reads the owner token of the grant that a key holds.
    /// </summary>
    /// <param name="state">The state that the key's value holds.</param>
    /// <returns>The owner token.</returns>
    /// <exception cref="ArgumentNullException">The state is null.</exception>
    /// <exception cref="CoordinationException">
    /// The state holds no owner token or one that isn't valid, with code <c>unavailable</c> and the outcome known.
    /// </exception>
    public static OwnerToken ReadOwner(EtcdState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (state.Owner is not { } owner)
        {
            throw Unreadable(null);
        }

        try
        {
            return new OwnerToken(owner);
        }
        catch (ArgumentException exception)
        {
            throw Unreadable(exception);
        }
    }

    /// <summary>
    /// Reads the index and the capacity of the semaphore slot that a key holds.
    /// </summary>
    /// <param name="state">The state that the key's value holds.</param>
    /// <returns>The slot's index, from 0 to below the capacity, and the capacity, from 1 to the largest.</returns>
    /// <exception cref="ArgumentNullException">The state is null.</exception>
    /// <exception cref="CoordinationException">
    /// The state holds no slot or no capacity, or one out of range, with code <c>unavailable</c> and the outcome known.
    /// </exception>
    public static (int Slot, int Capacity) ReadSlot(EtcdState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (
            state.Slot is not { } slot
            || state.Capacity is not { } capacity
            || capacity is < 1 or > CoordinationLimits.MaxSemaphoreCapacity
            || slot < 0
            || slot >= capacity
        )
        {
            throw Unreadable(null);
        }

        return (slot, capacity);
    }

    /// <summary>
    /// Reads the value of the leader whose leadership a key holds.
    /// </summary>
    /// <param name="state">The state that the key's value holds.</param>
    /// <returns>The leader's value, which may be empty.</returns>
    /// <exception cref="ArgumentNullException">The state is null.</exception>
    /// <exception cref="CoordinationException">
    /// The state holds no leader's value, with code <c>unavailable</c> and the outcome known.
    /// </exception>
    public static byte[] ReadLeaderValue(EtcdState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        return state.Data ?? throw Unreadable(null);
    }

    /// <summary>
    /// Reads the payload of the last message that a topic's key holds.
    /// </summary>
    /// <param name="state">The state that the key's value holds.</param>
    /// <returns>The payload, which may be empty.</returns>
    /// <exception cref="ArgumentNullException">The state is null.</exception>
    /// <exception cref="CoordinationException">
    /// The state holds no payload, or one longer than <see cref="CoordinationLimits.MaxPayloadLength"/> bytes, with code
    /// <c>unavailable</c> and the outcome known.
    /// </exception>
    public static byte[] ReadPayload(EtcdState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (state.Data is { Length: <= CoordinationLimits.MaxPayloadLength } payload)
        {
            return payload;
        }

        throw Unreadable(null);
    }

    /// <summary>
    /// Reads the member of a group that a key holds.
    /// </summary>
    /// <param name="state">The state that the key's value holds.</param>
    /// <param name="session">The session whose lease the key is attached to.</param>
    /// <returns>The member.</returns>
    /// <exception cref="ArgumentNullException">The state or the session is null.</exception>
    /// <exception cref="CoordinationException">
    /// The state holds no node id or no address, or a member that isn't valid, with code <c>unavailable</c> and the
    /// outcome known.
    /// </exception>
    public static Member ReadGroupMember(EtcdState state, SessionId session)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(session);

        if (state.Node is not { } node || state.Address is not { } address)
        {
            throw Unreadable(null);
        }

        try
        {
            var metadata = ToMetadata(state.Metadata);
            return new Member(session, node, address) { Metadata = metadata };
        }
        catch (ArgumentException exception)
        {
            throw Unreadable(exception);
        }
    }

    /// <summary>
    /// Copies the metadata that a value holds into the form a member holds it in.
    /// </summary>
    /// <param name="metadata">The metadata, or null when the value holds none.</param>
    /// <returns>The metadata, empty when the value holds none.</returns>
    private static ImmutableDictionary<string, string> ToMetadata(
        Dictionary<string, string>? metadata
    )
    {
        if (metadata is null)
        {
            return ImmutableDictionary<string, string>.Empty;
        }

        var builder = ImmutableDictionary.CreateBuilder<string, string>();
        foreach (var (name, value) in metadata)
        {
            builder.Add(name, value);
        }

        return builder.ToImmutable();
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
