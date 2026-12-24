// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Notifications;

/// <summary>
/// What one attempt knows of a topic that a group writes.
/// </summary>
/// <param name="topic">The key of the topic.</param>
/// <param name="path">The path of the topic's key.</param>
internal sealed class ConsulTopicState(CoordinationKey topic, string path)
{
    public CoordinationKey Topic { get; } = topic;

    public string Path { get; } = path;

    public ConsulKvEntry? Stored { get; set; }

    public ConsulTopic Current { get; set; } = ConsulTopic.Empty;
}
