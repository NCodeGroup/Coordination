// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Notifications;

/// <summary>
/// A topic as its key holds it: the number of its last message and the payloads of its most recent messages, oldest
/// first, which carry the numbers that end at the last.
/// </summary>
// ADR-1015 rule 6 and ADR-1043 rules 1 and 3.
internal sealed class ConsulTopic
{
    /// <summary>
    /// Gets the topic whose key is absent, which has no message.
    /// </summary>
    public static ConsulTopic Empty { get; } = new(0, []);

    /// <summary>
    /// Creates a topic.
    /// </summary>
    /// <param name="count">The number of the last message, or 0 when the topic has none.</param>
    /// <param name="messages">The payloads of the most recent messages, oldest first.</param>
    // A classic constructor, since a primary one can't be private: only Empty, Read and Append build a topic, so it
    // keeps the array of messages that they fill and no caller holds.
    private ConsulTopic(long count, byte[][] messages)
    {
        Count = count;
        Messages = messages;
    }

    /// <summary>
    /// Gets the number of the last message, or 0 when the topic has none.
    /// </summary>
    public long Count { get; }

    /// <summary>
    /// Gets the payloads of the most recent messages, oldest first, the last numbered by <see cref="Count"/>.
    /// </summary>
    public byte[][] Messages { get; }

    /// <summary>
    /// Gets the number of the oldest message that the topic keeps, or the number after the last when it keeps none.
    /// </summary>
    public long Oldest => Count - Messages.Length + 1;

    /// <summary>
    /// Reads the topic that a read of its key found.
    /// </summary>
    /// <param name="found">The read of the topic's key.</param>
    /// <returns>The topic, or <see cref="Empty"/> when the key is absent.</returns>
    /// <exception cref="ArgumentNullException">The read is null.</exception>
    /// <exception cref="CoordinationException">
    /// The key's value isn't one the provider wrote, with code <c>unavailable</c> and the outcome known.
    /// </exception>
    public static ConsulTopic Of(ConsulKvRead found)
    {
        ArgumentNullException.ThrowIfNull(found);

        var stored = found.Entries.IsEmpty ? null : found.Entries[0];

        return Read(stored);
    }

    /// <summary>
    /// Reads the topic that its key holds.
    /// </summary>
    /// <param name="stored">The key as a read found it, or null when it is absent.</param>
    /// <returns>The topic, or <see cref="Empty"/> when the key is absent.</returns>
    /// <exception cref="CoordinationException">
    /// The key's value isn't one the provider wrote, as when it holds no list of messages, keeps more messages than its
    /// count or a payload longer than <see cref="CoordinationLimits.MaxPayloadLength"/> bytes, with code
    /// <c>unavailable</c> and the outcome known.
    /// </exception>
    public static ConsulTopic Read(ConsulKvEntry? stored)
    {
        if (stored is null)
        {
            return Empty;
        }

        var state = ConsulStates.Read(stored.Value);
        if (state.Messages is not { } messages || messages.Length > state.Count)
        {
            throw ConsulStates.Unreadable(null);
        }

        foreach (var message in messages)
        {
            if (message is not { Length: <= CoordinationLimits.MaxPayloadLength })
            {
                throw ConsulStates.Unreadable(null);
            }
        }

        return new ConsulTopic(state.Count, messages);
    }

    /// <summary>
    /// Returns the topic once a message is published on it: its count raised by one and the message kept last, after
    /// the most recent of the messages it keeps.
    /// </summary>
    /// <param name="payload">The payload of the message.</param>
    /// <param name="kept">The most messages that the topic keeps, at least 1.</param>
    /// <returns>The topic with the message.</returns>
    /// <exception cref="ArgumentNullException">The payload is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The number of messages kept is below 1.</exception>
    public ConsulTopic Append(byte[] payload, int kept)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentOutOfRangeException.ThrowIfLessThan(kept, 1);

        var older = Math.Min(Messages.Length, kept - 1);
        var messages = new byte[older + 1][];
        Array.Copy(Messages, Messages.Length - older, messages, 0, older);
        messages[older] = payload;

        return new ConsulTopic(Count + 1, messages);
    }

    /// <summary>
    /// Writes the value of the topic's key.
    /// </summary>
    /// <param name="topic">The topic's key.</param>
    /// <returns>The value's UTF-8 JSON.</returns>
    /// <exception cref="ArgumentNullException">The topic's key is null.</exception>
    public byte[] Write(CoordinationKey topic) => ConsulStates.WriteTopic(topic, Count, Messages);
}
