// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Text.Json;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Values;

/// <summary>
/// Writes and reads the values that the provider keeps under a primitive's keys.
/// </summary>
// ADR-1041 rule 3.
internal static class ConsulStates
{
    /// <summary>
    /// The version of the value's format that the provider writes and reads.
    /// </summary>
    public const int CurrentVersion = 1;

    /// <summary>
    /// The message of the failure when a value isn't one the provider wrote.
    /// </summary>
    public const string UnreadableMessage =
        "A value under the provider's key prefix in Consul isn't one the provider wrote, so the operation stopped.";

    /// <summary>
    /// Writes the value of a key that holds no state but its key, such as an occurrence's.
    /// </summary>
    /// <param name="key">The key the value belongs to.</param>
    /// <returns>The value's UTF-8 JSON.</returns>
    /// <exception cref="ArgumentNullException">The key is null.</exception>
    public static byte[] WriteKey(CoordinationKey key)
    {
        var segments = SegmentsOf(key);
        var state = new ConsulState
        {
            Version = CurrentVersion,
            Key = segments,
            Count = 0,
        };

        return Serialize(state);
    }

    /// <summary>
    /// Writes the value of a key that holds a count, such as a counter's, a sequence's or a set's.
    /// </summary>
    /// <param name="key">The key the value belongs to.</param>
    /// <param name="count">The count.</param>
    /// <returns>The value's UTF-8 JSON.</returns>
    /// <exception cref="ArgumentNullException">The key is null.</exception>
    public static byte[] WriteCount(CoordinationKey key, long count)
    {
        var segments = SegmentsOf(key);
        var state = new ConsulState
        {
            Version = CurrentVersion,
            Key = segments,
            Count = count,
        };

        return Serialize(state);
    }

    /// <summary>
    /// Writes the value of a set's member.
    /// </summary>
    /// <param name="key">The key of the set.</param>
    /// <param name="member">The member.</param>
    /// <returns>The value's UTF-8 JSON.</returns>
    /// <exception cref="ArgumentNullException">The key or the member is null.</exception>
    public static byte[] WriteMember(CoordinationKey key, KeySegment member)
    {
        ArgumentNullException.ThrowIfNull(member);

        var segments = SegmentsOf(key);
        var value = ToValue(member);
        var state = new ConsulState
        {
            Version = CurrentVersion,
            Key = segments,
            Count = 0,
            Member = value,
        };

        return Serialize(state);
    }

    /// <summary>
    /// Writes the value of a record's key.
    /// </summary>
    /// <param name="key">The key of the record.</param>
    /// <param name="data">The record's bytes.</param>
    /// <returns>The value's UTF-8 JSON.</returns>
    /// <exception cref="ArgumentNullException">The key is null.</exception>
    public static byte[] WriteRecord(CoordinationKey key, ReadOnlyMemory<byte> data)
    {
        var segments = SegmentsOf(key);
        var depth = key.PartitionDepth > 0 ? key.PartitionDepth : (int?)null;
        var bytes = data.ToArray();
        var state = new ConsulState
        {
            Version = CurrentVersion,
            Key = segments,
            Count = 0,
            Depth = depth,
            Record = bytes,
        };

        return Serialize(state);
    }

    /// <summary>
    /// Writes the value of a grant's key, such as a lease's or a semaphore slot's.
    /// </summary>
    /// <param name="key">The key of the resource that the grant holds.</param>
    /// <param name="owner">The owner token of the grant.</param>
    /// <returns>The value's UTF-8 JSON.</returns>
    /// <exception cref="ArgumentNullException">The key or the owner token is null.</exception>
    public static byte[] WriteGrant(CoordinationKey key, OwnerToken owner) =>
        WriteGrant(key, owner, ReadOnlyMemory<byte>.Empty);

    /// <summary>
    /// Writes the value of a grant's key with the value that its holder publishes, such as a leader's.
    /// </summary>
    /// <param name="key">The key of the resource that the grant holds.</param>
    /// <param name="owner">The owner token of the grant.</param>
    /// <param name="data">The value that the holder publishes, which the value leaves out when it is empty.</param>
    /// <returns>The value's UTF-8 JSON.</returns>
    /// <exception cref="ArgumentNullException">The key or the owner token is null.</exception>
    public static byte[] WriteGrant(
        CoordinationKey key,
        OwnerToken owner,
        ReadOnlyMemory<byte> data
    )
    {
        ArgumentNullException.ThrowIfNull(owner);

        var segments = SegmentsOf(key);
        var published = data.IsEmpty ? null : data.ToArray();
        var state = new ConsulState
        {
            Version = CurrentVersion,
            Key = segments,
            Count = 0,
            Owner = owner.Value,
            Data = published,
        };

        return Serialize(state);
    }

    /// <summary>
    /// Writes the value of a topic's key: its last number and the payloads of its most recent messages.
    /// </summary>
    /// <param name="topic">The topic.</param>
    /// <param name="count">The number of the topic's last message, or 0 when it has none.</param>
    /// <param name="messages">
    /// The payloads of the most recent messages, oldest first, the last numbered by the count.
    /// </param>
    /// <returns>The value's UTF-8 JSON.</returns>
    /// <exception cref="ArgumentNullException">The topic or the messages are null.</exception>
    public static byte[] WriteTopic(CoordinationKey topic, long count, byte[][] messages)
    {
        ArgumentNullException.ThrowIfNull(topic);
        ArgumentNullException.ThrowIfNull(messages);

        var segments = SegmentsOf(topic);
        var state = new ConsulState
        {
            Version = CurrentVersion,
            Key = segments,
            Count = count,
            Messages = messages,
        };

        return Serialize(state);
    }

    /// <summary>
    /// Writes the value of a group's member: the member's node id, address and metadata.
    /// </summary>
    /// <param name="group">The group.</param>
    /// <param name="member">The member.</param>
    /// <returns>The value's UTF-8 JSON, which leaves out metadata when the member has none.</returns>
    /// <exception cref="ArgumentNullException">The group or the member is null.</exception>
    public static byte[] WriteGroupMember(CoordinationKey group, Member member)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(member);

        var segments = SegmentsOf(group);
        Dictionary<string, string>? metadata = null;
        if (member.Metadata.Count > 0)
        {
            metadata = new Dictionary<string, string>(member.Metadata, StringComparer.Ordinal);
        }

        var state = new ConsulState
        {
            Version = CurrentVersion,
            Key = segments,
            Count = 0,
            Node = member.NodeId,
            Address = member.Address,
            Metadata = metadata,
        };

        return Serialize(state);
    }

    /// <summary>
    /// Writes the value of a session's marker key, which belongs to no key of a primitive.
    /// </summary>
    /// <returns>The value's UTF-8 JSON, whose key has no segment.</returns>
    public static byte[] WriteMarker()
    {
        var state = new ConsulState
        {
            Version = CurrentVersion,
            Key = [],
            Count = 0,
        };

        return Serialize(state);
    }

    /// <summary>
    /// Writes a state that was read again with another count, keeping the key it belongs to.
    /// </summary>
    /// <param name="state">The state as it was read.</param>
    /// <param name="count">The count to write.</param>
    /// <returns>The value's UTF-8 JSON.</returns>
    /// <exception cref="ArgumentNullException">The state is null.</exception>
    public static byte[] WithCount(ConsulState state, long count)
    {
        ArgumentNullException.ThrowIfNull(state);

        var changed = new ConsulState
        {
            Version = CurrentVersion,
            Key = state.Key,
            Count = count,
        };

        return Serialize(changed);
    }

    /// <summary>
    /// Reads the value that a key of a primitive holds.
    /// </summary>
    /// <param name="value">The value's bytes, or null when the key holds none.</param>
    /// <returns>The state that the value holds.</returns>
    /// <exception cref="CoordinationException">
    /// The value is null or isn't one the provider wrote, with code <c>unavailable</c> and the outcome known.
    /// </exception>
    public static ConsulState Read(byte[]? value)
    {
        if (value is null)
        {
            throw Unreadable(null);
        }

        ConsulState? state;
        try
        {
            state = JsonSerializer.Deserialize(value, ConsulStateContext.Default.ConsulState);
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
    /// Reads the count that a key holds, such as a counter's, a sequence's or a set's.
    /// </summary>
    /// <param name="stored">The key as a read found it, or null when it is absent.</param>
    /// <returns>The count that the key holds, or 0 when it is absent.</returns>
    /// <exception cref="CoordinationException">
    /// The key's value isn't one the provider wrote, with code <c>unavailable</c> and the outcome known.
    /// </exception>
    public static long CountOf(ConsulKvEntry? stored) =>
        stored is null ? 0 : Read(stored.Value).Count;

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
        var state = Read(value);
        if (state.Member is not { } member)
        {
            throw Unreadable(null);
        }

        return SegmentOf(member);
    }

    /// <summary>
    /// Reads the key and the bytes that a record's key holds.
    /// </summary>
    /// <param name="keyspace">The keyspace of the record.</param>
    /// <param name="value">The value's bytes, or null when the key holds none.</param>
    /// <returns>The record's key, with its partition depth, and its bytes.</returns>
    /// <exception cref="ArgumentNullException">The keyspace is null.</exception>
    /// <exception cref="CoordinationException">
    /// The value isn't one the provider wrote, or holds no record or a key that isn't valid, with code
    /// <c>unavailable</c> and the outcome known.
    /// </exception>
    public static (CoordinationKey Key, byte[] Data) ReadRecord(Keyspace keyspace, byte[]? value)
    {
        ArgumentNullException.ThrowIfNull(keyspace);

        var state = Read(value);
        if (state.Record is not { } data)
        {
            throw Unreadable(null);
        }

        var segments = new KeySegment[state.Key.Length];
        for (var position = 0; position < segments.Length; position++)
        {
            segments[position] = SegmentOf(state.Key[position]);
        }

        try
        {
            var key = new CoordinationKey(keyspace, segments) { PartitionDepth = state.Depth ?? 0 };

            return (key, data);
        }
        catch (ArgumentException exception)
        {
            throw Unreadable(exception);
        }
    }

    /// <summary>
    /// Reads the owner token that a grant's key holds.
    /// </summary>
    /// <param name="value">The value's bytes, or null when the key holds none.</param>
    /// <returns>The owner token.</returns>
    /// <exception cref="CoordinationException">
    /// The value isn't one the provider wrote, or holds no owner token or one that isn't valid, with code
    /// <c>unavailable</c> and the outcome known.
    /// </exception>
    public static OwnerToken ReadOwner(byte[]? value)
    {
        var state = Read(value);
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
    /// Reads the value that a grant's holder publishes, such as a leader's, from the grant's key.
    /// </summary>
    /// <param name="value">The value's bytes, or null when the key holds none.</param>
    /// <returns>The published value, empty when the key holds none.</returns>
    /// <exception cref="CoordinationException">
    /// The value isn't one the provider wrote, with code <c>unavailable</c> and the outcome known.
    /// </exception>
    public static byte[] ReadData(byte[]? value)
    {
        var state = Read(value);

        return state.Data ?? [];
    }

    /// <summary>
    /// Reads the member of a group that a key holds.
    /// </summary>
    /// <param name="value">The value's bytes, or null when the key holds none.</param>
    /// <param name="session">The session that holds the key.</param>
    /// <returns>The member.</returns>
    /// <exception cref="ArgumentNullException">The session is null.</exception>
    /// <exception cref="CoordinationException">
    /// The value isn't one the provider wrote, or holds no node id, no address or a member that isn't valid, with code
    /// <c>unavailable</c> and the outcome known.
    /// </exception>
    public static Member ReadGroupMember(byte[]? value, SessionId session)
    {
        ArgumentNullException.ThrowIfNull(session);

        var state = Read(value);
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
    /// Creates the failure of a value that isn't one the provider wrote.
    /// </summary>
    /// <param name="inner">The exception that showed it, or null.</param>
    /// <returns>The failure, which is <c>unavailable</c> and not applied.</returns>
    public static CoordinationException Unreadable(Exception? inner) =>
        new(CoordinationErrorCodes.Unavailable, outcomeUnknown: false, UnreadableMessage, inner);

    /// <summary>
    /// Maps a segment as a value holds it to a key segment.
    /// </summary>
    /// <param name="value">The segment's value, or null.</param>
    /// <returns>The key segment.</returns>
    /// <exception cref="CoordinationException">
    /// The value is null, holds no field or more than one, or isn't valid, with code <c>unavailable</c> and the
    /// outcome known.
    /// </exception>
    private static KeySegment SegmentOf(ConsulSegmentValue? value)
    {
        try
        {
            return (value?.Text, value?.Number, value?.Uuid) switch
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
    /// Writes the typed segments of a key as a value holds them.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <returns>Each segment of the key, in order, with only the field of its kind set.</returns>
    /// <exception cref="ArgumentNullException">The key is null.</exception>
    private static ConsulSegmentValue[] SegmentsOf(CoordinationKey key)
    {
        ArgumentNullException.ThrowIfNull(key);

        var segments = new ConsulSegmentValue[key.Segments.Length];
        for (var position = 0; position < segments.Length; position++)
        {
            segments[position] = ToValue(key.Segments[position]);
        }

        return segments;
    }

    /// <summary>
    /// Maps a key segment to the form that a value holds it in.
    /// </summary>
    /// <param name="segment">The segment.</param>
    /// <returns>The segment's value, with only the field of its kind set.</returns>
    private static ConsulSegmentValue ToValue(KeySegment segment) =>
        segment.Kind switch
        {
            KeySegmentKind.Text => new ConsulSegmentValue { Text = segment.Text },
            KeySegmentKind.Number => new ConsulSegmentValue { Number = segment.Number },
            _ => new ConsulSegmentValue { Uuid = segment.Uuid },
        };

    /// <summary>
    /// Copies the metadata that a value holds into the form that a member holds it in.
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

        return ImmutableDictionary.CreateRange(StringComparer.Ordinal, metadata);
    }

    /// <summary>
    /// Writes a state as the value that a key of a primitive holds.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <returns>The value's UTF-8 JSON.</returns>
    private static byte[] Serialize(ConsulState state) =>
        JsonSerializer.SerializeToUtf8Bytes(state, ConsulStateContext.Default.ConsulState);
}
